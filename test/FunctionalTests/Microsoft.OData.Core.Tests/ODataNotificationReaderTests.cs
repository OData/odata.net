//---------------------------------------------------------------------
// <copyright file="ODataNotificationReaderTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.OData.Tests
{
    public class ODataNotificationReaderTests : IDisposable
    {
        private MemoryStream stream;
        private TextReader reader;
        private TextWriter streamListenerWriter;
        private IODataStreamListener streamListener;

        public ODataNotificationReaderTests()
        {
            this.stream = new MemoryStream();
            this.reader = new StreamReader(this.stream, encoding: Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
            this.streamListenerWriter = new StreamWriter(this.stream, encoding: Encoding.UTF8, bufferSize: 1024, leaveOpen: true);
            this.streamListener = new MockODataStreamListener(this.streamListenerWriter);
        }

        [Theory]
        [InlineData(true, "StreamDisposed")]
        [InlineData(false, "StreamDisposedAsync")]
        public void NotificationReaderDisposeShouldInvokeStreamDisposed(bool synchronous, string expected)
        {
            // We care about the notification reader being disposed
            // We don't care about the reader passed to the notification reader
            using (var notificationReader = new ODataNotificationReader(
                this.reader,
                this.streamListener,
                synchronous))
            {
            }

            var result = ReadStreamContents();

            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(true, "StreamDisposed")]
        [InlineData(false, "StreamDisposedAsync")]
        public void NotificationReaderDisposeShouldBeIdempotent(bool synchronous, string expected)
        {
            var notificationReader = new ODataNotificationReader(
                this.reader,
                this.streamListener,
                synchronous);

            // 1st call to Dispose
            notificationReader.Dispose();
            // 2nd call to Dispose
            notificationReader.Dispose();

            var result = ReadStreamContents();

            // StreamDisposed/StreamDisposeAsync was written only once
            Assert.Equal(expected, result);
        }

#if NETCOREAPP3_1_OR_GREATER
        [Fact]
        public async Task NotificationReaderDisposeAsyncShouldInvokeStreamDisposedAsync()
        {
            await using (var notificationReader = new ODataNotificationReader(
                this.reader,
                this.streamListener)) // `synchronous` argument becomes irrelevant since we'll directly call DisposeAsync
            {
            }

            var result = await this.ReadStreamContentsAsync();

            Assert.Equal("StreamDisposedAsync", result);
        }

        [Fact]
        public async Task NotificationReaderDisposeAsyncShouldBeIdempotentAsync()
        {
            var notificationReader = new ODataNotificationReader(
                this.reader,
                this.streamListener);

            // 1st call to DisposeAsync
            await notificationReader.DisposeAsync();
            // 2nd call to DisposeAsync
            await notificationReader.DisposeAsync();

            var result = await this.ReadStreamContentsAsync();

            // StreamDisposeAsync was written only once
            Assert.Equal("StreamDisposedAsync", result);
        }

#else
        [Fact]
        public async Task NotificationReaderDisposeAsyncShouldInvokeStreamDisposedAsync()
        {
            using (var notificationReader = new ODataNotificationReader(
                this.reader,
                this.streamListener,
                /*synchronous*/ false))
            {
            }

            var result = await this.ReadStreamContentsAsync();

            Assert.Equal("StreamDisposedAsync", result);
        }
#endif
#if NETCOREAPP3_1_OR_GREATER
        [Theory]
        [InlineData(true, "cat", 3)]
        [InlineData(false, "cat", 3)]
        [InlineData(true, "cat", 4)]
        [InlineData(false, "cat", 4)]
        [InlineData(true, "", 3)]
        [InlineData(false, "", 3)]
        [InlineData(true, "cat", 0)]
        [InlineData(false, "cat", 0)]
        [InlineData(true, "catdog", 3)]
        [InlineData(false, "catdog", 3)]
        public async Task ArrayBlockRead_ForwardsExactTaskAndArguments(bool synchronous, string text, int count)
        {
            var underlying = new RecordingBlockReader(text);
            var listener = new RecordingStreamListener();
            using var notificationReader = new ODataNotificationReader(underlying, listener, synchronous);
            int position = 0;
            int calls = 0;
            do
            {
                char[] buffer = { '#', '#', '#', '#', '#', '#' };
                int expectedCount = Math.Min(count, text.Length - position);
                var completion = new TaskCompletionSource<int>();
                underlying.NextTask = completion.Task;

                Task<int> task = notificationReader.ReadBlockAsync(buffer, 1, count);

                Assert.Same(completion.Task, task);
                Assert.False(task.IsCompleted);
                Assert.Equal(++calls, underlying.CallCount);
                Assert.Same(buffer, underlying.Buffer);
                Assert.Equal(1, underlying.Index);
                Assert.Equal(count, underlying.Count);
                completion.SetResult(expectedCount);
                Assert.Equal(expectedCount, await task);
                Assert.Equal(text.Substring(position, expectedCount), new string(buffer, 1, expectedCount));
                Assert.Equal('#', buffer[0]);
                for (int index = 1 + expectedCount; index < buffer.Length; index++)
                {
                    Assert.Equal('#', buffer[index]);
                }

                position += expectedCount;
            }
            while (count != 0 && position < text.Length);

            for (int attempt = 0; attempt < 2; attempt++)
            {
                char[] buffer = { '#', '#', '#', '#', '#' };
                int requestedCount = count == 0 ? 0 : 3;
                var completion = new TaskCompletionSource<int>();
                underlying.NextTask = completion.Task;
                Task<int> task = notificationReader.ReadBlockAsync(buffer, 1, requestedCount);
                Assert.Same(completion.Task, task);
                Assert.Equal(++calls, underlying.CallCount);
                Assert.Same(buffer, underlying.Buffer);
                Assert.Equal(1, underlying.Index);
                Assert.Equal(requestedCount, underlying.Count);
                completion.SetResult(0);
                Assert.Equal(0, await task);
                Assert.Equal("#####", new string(buffer));
            }

            Assert.Equal(0, listener.SyncDisposals);
            Assert.Equal(0, listener.AsyncDisposals);
        }

        [Theory]
        [InlineData(true, "null")]
        [InlineData(false, "null")]
        [InlineData(true, "index")]
        [InlineData(false, "index")]
        [InlineData(true, "count")]
        [InlineData(false, "count")]
        [InlineData(true, "range")]
        [InlineData(false, "range")]
        [InlineData(true, "fault")]
        [InlineData(false, "fault")]
        [InlineData(true, "cancel")]
        [InlineData(false, "cancel")]
        public async Task ArrayBlockRead_PreservesUnderlyingFailures(bool synchronous, string outcome)
        {
            char[] buffer = outcome == "null" ? null : new char[5];
            int index = outcome == "index" ? -1 : 1;
            int count = outcome == "count" ? -1 : outcome == "range" ? 5 : 3;
            var underlying = new RecordingBlockReader("cat");
            var listener = new RecordingStreamListener();
            using var notificationReader = new ODataNotificationReader(underlying, listener, synchronous);

            if (outcome == "fault" || outcome == "cancel")
            {
                var failure = new IOException("Read failed.");
                var cancellation = new CancellationToken(true);
                underlying.NextTask = outcome == "fault" ? Task.FromException<int>(failure) : Task.FromCanceled<int>(cancellation);
                Task<int> task = notificationReader.ReadBlockAsync(buffer, index, count);
                Assert.Same(underlying.NextTask, task);
                if (outcome == "fault")
                {
                    Assert.True(task.IsFaulted);
                    Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => task));
                }
                else
                {
                    Assert.True(task.IsCanceled);
                    var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
                    Assert.Equal(cancellation, exception.CancellationToken);
                }
            }
            else
            {
                Exception directException = Record.Exception(() => { underlying.ReadBlockAsync(buffer, index, count); });
                Assert.NotNull(directException);
                if (outcome == "null")
                {
                    Assert.IsType<ArgumentNullException>(directException);
                }
                else if (outcome == "range")
                {
                    Assert.IsType<ArgumentException>(directException);
                }
                else
                {
                    Assert.IsType<ArgumentOutOfRangeException>(directException);
                }

                underlying.SynchronousException = directException;
                Exception forwardedException = Record.Exception(() => { notificationReader.ReadBlockAsync(buffer, index, count); });
                Assert.Same(directException, forwardedException);
            }

            Assert.Equal(outcome == "fault" || outcome == "cancel" ? 1 : 2, underlying.CallCount);
            Assert.Same(buffer, underlying.Buffer);
            Assert.Equal(index, underlying.Index);
            Assert.Equal(count, underlying.Count);
            Assert.Equal(0, listener.SyncDisposals);
            Assert.Equal(0, listener.AsyncDisposals);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(false, true)]
        public async Task ArrayBlockRead_PreservesNotificationLifecycle(bool synchronous, bool disposeAsyncFirst)
        {
            var underlying = new RecordingBlockReader("cat") { NextTask = Task.FromResult(3) };
            var listener = new RecordingStreamListener();
            var notificationReader = new ODataNotificationReader(underlying, listener, synchronous);
            char[] buffer = { '#', '#', '#', '#', '#' };
            Assert.Equal(3, await notificationReader.ReadBlockAsync(buffer, 1, 3));
            Assert.Equal("#cat#", new string(buffer));
            Assert.Equal(0, listener.SyncDisposals);
            Assert.Equal(0, listener.AsyncDisposals);
            Assert.Equal(0, underlying.DisposeCount);

            if (disposeAsyncFirst)
            {
                await notificationReader.DisposeAsync();
                await notificationReader.DisposeAsync();
                notificationReader.Dispose();
            }
            else
            {
                notificationReader.Dispose();
                notificationReader.Dispose();
                await notificationReader.DisposeAsync();
            }

            Assert.Equal(!disposeAsyncFirst && synchronous ? 1 : 0, listener.SyncDisposals);
            Assert.Equal(disposeAsyncFirst || !synchronous ? 1 : 0, listener.AsyncDisposals);
            Assert.Equal(3, underlying.DisposeCount);
            Exception directException = Record.Exception(() => { underlying.ReadBlockAsync(buffer, 1, 3); });
            Assert.IsType<ObjectDisposedException>(directException);
            underlying.SynchronousException = directException;
            Assert.Same(directException, Record.Exception(() => { notificationReader.ReadBlockAsync(buffer, 1, 3); }));
        }

        [Theory]
        [InlineData(true, 0)]
        [InlineData(false, 0)]
        [InlineData(true, 1)]
        [InlineData(false, 1)]
        [InlineData(true, 4095)]
        [InlineData(false, 4095)]
        [InlineData(true, 4096)]
        [InlineData(false, 4096)]
        [InlineData(true, 4097)]
        [InlineData(false, 4097)]
        [InlineData(true, 65537)]
        [InlineData(false, 65537)]
        public async Task ArrayBlockRead_MatchesSynchronousBlocksAtBufferBoundaries(bool synchronous, int length)
        {
            string text = new string('x', length);
            using var control = new StringReader(text);
            using var syncReader = new ODataNotificationReader(new StringReader(text), new RecordingStreamListener());
            using var asyncReader = new ODataNotificationReader(new StringReader(text), new RecordingStreamListener(), synchronous);
            int position = 0;
            int count;
            do
            {
                char[] expected = Enumerable.Repeat('#', 4098).ToArray();
                char[] syncBuffer = Enumerable.Repeat('#', 4098).ToArray();
                char[] asyncBuffer = Enumerable.Repeat('#', 4098).ToArray();
                count = control.ReadBlock(expected, 1, 4096);
                Assert.Equal(count, syncReader.ReadBlock(syncBuffer, 1, 4096));
                Assert.Equal(count, await asyncReader.ReadBlockAsync(asyncBuffer, 1, 4096));
                Assert.Equal(expected, syncBuffer);
                Assert.Equal(expected, asyncBuffer);
                Assert.Equal('#', asyncBuffer[0]);
                Assert.Equal('#', asyncBuffer[4097]);
                position += count;
            }
            while (count != 0);

            Assert.Equal(length, position);
            char[] eof = { '#', '#' };
            Assert.Equal(0, await asyncReader.ReadBlockAsync(eof, 1, 1));
            Assert.Equal("##", new string(eof));
            Assert.Equal(0, await asyncReader.ReadBlockAsync(eof, 1, 0));
            Assert.Equal("##", new string(eof));
        }

        [Theory]
        [InlineData(true, "throw")]
        [InlineData(false, "throw")]
        [InlineData(true, "fault")]
        [InlineData(false, "fault")]
        [InlineData(true, "cancel")]
        [InlineData(false, "cancel")]
        public async Task ArrayBlockRead_PreservesPartialWritesRetryAndCleanup(bool synchronous, string outcome)
        {
            var failure = new IOException("Block reading stopped.");
            var cancellation = new CancellationToken(true);
            var underlying = new RecordingBlockReader("catdog");
            var listener = new RecordingStreamListener();
            var notificationReader = new ODataNotificationReader(underlying, listener, synchronous);
            char[] buffer = { '#', '#', '#', '#', '#' };
            try
            {
                if (outcome == "throw")
                {
                    underlying.SynchronousException = failure;
                    Exception error = Record.Exception(() => { notificationReader.ReadBlockAsync(buffer, 1, 3); });
                    Assert.Same(failure, error);
                    Assert.Equal("#####", new string(buffer));
                }
                else
                {
                    var completion = new TaskCompletionSource<int>();
                    underlying.NextTask = outcome == "fault" ? Task.FromException<int>(failure) : completion.Task;
                    Task<int> task = notificationReader.ReadBlockAsync(buffer, 1, 3);
                    Assert.Same(underlying.NextTask, task);
                    if (outcome == "fault")
                    {
                        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => task));
                    }
                    else
                    {
                        Assert.False(task.IsCompleted);
                        completion.SetCanceled();
                        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
                        Assert.True(task.IsCanceled);
                    }

                    Assert.Equal("#cat#", new string(buffer));
                }

                Assert.Equal(0, underlying.DisposeCount);
                Assert.Equal(0, listener.SyncDisposals);
                Assert.Equal(0, listener.AsyncDisposals);
                underlying.SynchronousException = null;
                underlying.NextTask = Task.FromResult(3);
                Array.Fill(buffer, '#');
                Task<int> retry = notificationReader.ReadBlockAsync(buffer, 1, 3);
                Assert.Same(underlying.NextTask, retry);
                Assert.Equal(3, await retry);
                Assert.Equal(outcome == "throw" ? "#cat#" : "#dog#", new string(buffer));
                if (outcome == "throw")
                {
                    Assert.Equal(3, await notificationReader.ReadBlockAsync(buffer, 1, 3));
                    Assert.Equal("#dog#", new string(buffer));
                }

                underlying.NextTask = Task.FromResult(0);
                Array.Fill(buffer, '#');
                Assert.Equal(0, await notificationReader.ReadBlockAsync(buffer, 1, 3));
                Assert.Equal("#####", new string(buffer));
                Assert.Equal(outcome == "throw" ? 4 : 3, underlying.CallCount);
            }
            finally
            {
                if (synchronous)
                {
                    notificationReader.Dispose();
                }
                else
                {
                    await notificationReader.DisposeAsync();
                }
            }

            Assert.Equal(1, underlying.DisposeCount);
            Assert.Equal(synchronous ? 1 : 0, listener.SyncDisposals);
            Assert.Equal(synchronous ? 0 : 1, listener.AsyncDisposals);
        }
#endif

        public void Dispose() // Fired after every test is ran
        {
            this.streamListenerWriter.Dispose();
            this.reader.Dispose();
            this.stream.Dispose();
        }

        private string ReadStreamContents()
        {
            string streamContents;

            using (var reader = new StreamReader(
                this.stream,
                encoding: Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                bufferSize: 1024,
                leaveOpen: true))
            {

                this.stream.Position = 0;
                streamContents = reader.ReadToEnd();
            }

            return streamContents;
        }

        private async Task<string> ReadStreamContentsAsync()
        {
            string  streamContents;

            using (var reader = new StreamReader(
                this.stream,
                encoding: Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true,
                bufferSize: 1024,
                leaveOpen: true))
            {

                this.stream.Position = 0;
                streamContents = await reader.ReadToEndAsync();
            }

            return streamContents;
        }

#if NETCOREAPP3_1_OR_GREATER
        private sealed class RecordingBlockReader : TextReader
        {
            private readonly StringReader source;

            public RecordingBlockReader(string text)
            {
                this.source = new StringReader(text);
            }

            public Task<int> NextTask { get; set; }
            public Exception SynchronousException { get; set; }
            public int CallCount { get; private set; }
            public char[] Buffer { get; private set; }
            public int Index { get; private set; }
            public int Count { get; private set; }
            public int DisposeCount { get; private set; }

            public override Task<int> ReadBlockAsync(char[] buffer, int index, int count)
            {
                this.CallCount++;
                this.Buffer = buffer;
                this.Index = index;
                this.Count = count;
                if (this.SynchronousException != null)
                {
                    throw this.SynchronousException;
                }

                this.source.ReadBlock(buffer, index, count);
                return this.NextTask;
            }

            protected override void Dispose(bool disposing)
            {
                this.DisposeCount++;
                this.source.Dispose();
                base.Dispose(disposing);
            }
        }

        private sealed class RecordingStreamListener : IODataStreamListener
        {
            public int SyncDisposals { get; private set; }
            public int AsyncDisposals { get; private set; }

            public void StreamDisposed()
            {
                this.SyncDisposals++;
            }

            public Task StreamDisposedAsync()
            {
                this.AsyncDisposals++;
                return Task.CompletedTask;
            }

            public void StreamRequested()
            {
                throw new NotImplementedException();
            }

            public Task StreamRequestedAsync()
            {
                throw new NotImplementedException();
            }
        }

#endif
        private class MockODataStreamListener : IODataStreamListener
        {
            private TextWriter writer;

            public MockODataStreamListener(TextWriter writer)
            {
                this.writer = writer;
            }

            public void StreamDisposed()
            {
                writer.Write("StreamDisposed");
                writer.Flush();
            }

            public async Task StreamDisposedAsync()
            {
                await writer.WriteAsync("StreamDisposedAsync").ConfigureAwait(false);
                await writer.FlushAsync().ConfigureAwait(false);
            }

            public void StreamRequested()
            {
                throw new NotImplementedException();
            }

            public Task StreamRequestedAsync()
            {
                throw new NotImplementedException();
            }
        }
    }
}
