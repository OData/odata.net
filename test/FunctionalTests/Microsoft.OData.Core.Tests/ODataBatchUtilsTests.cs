//---------------------------------------------------------------------
// <copyright file="ODataBatchUtilsTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.OData.Tests
{
    public class ODataBatchUtilsTests
    {
        [Theory]
        [InlineData(0, true, true)]
        [InlineData(1, true, true)]
        [InlineData(1024, true, true)]
        [InlineData(0, false, true)]
        [InlineData(1, false, true)]
        [InlineData(1024, false, true)]
        [InlineData(0, true, false)]
        [InlineData(1, true, false)]
        [InlineData(1024, true, false)]
        [InlineData(0, false, false)]
        [InlineData(1, false, false)]
        [InlineData(1024, false, false)]
        public async Task JsonBatchReferencePrefixesRetainReaderWriterValidation(int slashes, bool valid, bool asynchronous)
        {
            var baseUri = new Uri("http://example.test/odata/");
            string reference = baseUri.AbsoluteUri + new string('/', slashes) + (valid ? "$first/Rows" : "$First/Rows");
            string payload = "{\"requests\":[{\"id\":\"first\",\"method\":\"GET\",\"url\":\"http://example.test/odata/Rows\",\"headers\":{}},{\"id\":\"second\",\"method\":\"GET\",\"url\":\"" + reference + "\",\"dependsOn\":[\"first\"],\"headers\":{}}]}";
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(payload)))
            {
                var message = new InMemoryMessage { Stream = stream, Url = new Uri(baseUri, "$batch"), Method = "POST" };
                message.SetHeader("Content-Type", "application/json");
                using (var readerMessage = new ODataMessageReader((IODataRequestMessage)message, new ODataMessageReaderSettings { BaseUri = baseUri }))
                {
                    ODataBatchReader reader = asynchronous ? await readerMessage.CreateODataBatchReaderAsync() : readerMessage.CreateODataBatchReader();
                    Assert.True(asynchronous ? await reader.ReadAsync() : reader.Read());
                    Assert.Equal(ODataBatchReaderState.Initial, reader.State);
                    Assert.True(asynchronous ? await reader.ReadAsync() : reader.Read());
                    ODataBatchOperationRequestMessage first = asynchronous ? await reader.CreateOperationRequestMessageAsync() : reader.CreateOperationRequestMessage();
                    Assert.Equal("first", first.ContentId);
                    Assert.True(asynchronous ? await reader.ReadAsync() : reader.Read());
                    if (valid)
                    {
                        ODataBatchOperationRequestMessage operation = asynchronous ? await reader.CreateOperationRequestMessageAsync() : reader.CreateOperationRequestMessage();
                        Assert.Equal(reference, operation.Url.OriginalString);
                        while (asynchronous ? await reader.ReadAsync() : reader.Read())
                        {
                        }

                        Assert.Equal(ODataBatchReaderState.Completed, reader.State);
                    }
                    else
                    {
                        ODataException error = asynchronous ? await Assert.ThrowsAsync<ODataException>(() => reader.CreateOperationRequestMessageAsync()) : Assert.Throws<ODataException>(() => reader.CreateOperationRequestMessage());
                        Assert.Contains("First", error.Message);
                        Assert.Equal(ODataBatchReaderState.Exception, reader.State);
                        if (asynchronous)
                        {
                            await Assert.ThrowsAsync<ODataException>(() => reader.ReadAsync());
                        }
                        else
                        {
                            Assert.Throws<ODataException>(() => reader.Read());
                        }
                    }
                }
            }

            using (var output = new MemoryStream())
            {
                var message = new InMemoryMessage { Stream = output, Url = new Uri(baseUri, "$batch"), Method = "POST" };
                message.SetHeader("Content-Type", "application/json");
                using (var writerMessage = new ODataMessageWriter((IODataRequestMessage)message, new ODataMessageWriterSettings { BaseUri = baseUri, EnableMessageStreamDisposal = false }))
                {
                    ODataBatchWriter writer = asynchronous ? await writerMessage.CreateODataBatchWriterAsync() : writerMessage.CreateODataBatchWriter();
                    if (asynchronous)
                    {
                        await writer.WriteStartBatchAsync();
                    }
                    else
                    {
                        writer.WriteStartBatch();
                    }

                    if (asynchronous)
                    {
                        await writer.CreateOperationRequestMessageAsync("GET", new Uri(baseUri, "Rows"), "first");
                    }
                    else
                    {
                        writer.CreateOperationRequestMessage("GET", new Uri(baseUri, "Rows"), "first");
                    }

                    if (valid)
                    {
                        ODataBatchOperationRequestMessage operation = asynchronous ? await writer.CreateOperationRequestMessageAsync("GET", new Uri(reference), "second", BatchPayloadUriOption.AbsoluteUri, new[] { "first" }) : writer.CreateOperationRequestMessage("GET", new Uri(reference), "second", BatchPayloadUriOption.AbsoluteUri, new[] { "first" });
                        Assert.Equal(reference, operation.Url.OriginalString);
                        if (asynchronous)
                        {
                            await writer.WriteEndBatchAsync();
                        }
                        else
                        {
                            writer.WriteEndBatch();
                        }

                        Assert.Contains(reference, Encoding.UTF8.GetString(output.ToArray()));
                    }
                    else
                    {
                        ODataException error = asynchronous ? await Assert.ThrowsAsync<ODataException>(() => writer.CreateOperationRequestMessageAsync("GET", new Uri(reference), "second", BatchPayloadUriOption.AbsoluteUri, new[] { "first" })) : Assert.Throws<ODataException>(() => writer.CreateOperationRequestMessage("GET", new Uri(reference), "second", BatchPayloadUriOption.AbsoluteUri, new[] { "first" }));
                        Assert.Contains("First", error.Message);
                    }
                }
            }
        }

#if NETCOREAPP3_1_OR_GREATER
        [Theory]
        [InlineData(1024)]
        [InlineData(2048)]
        [InlineData(4096)]
        public void ReferencePrefixValidationAllocatesOnlyReferenceId(int slashes)
        {
            Uri uri = new Uri(new string('/', slashes) + "$first/Rows", UriKind.Relative);
            string[] dependencies = { "first" };
            ODataBatchUtils.ValidateReferenceUri(uri, dependencies, null);
            long before = GC.GetAllocatedBytesForCurrentThread();
            ODataBatchUtils.ValidateReferenceUri(uri, dependencies, null);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(allocated <= 4096, $"Allocated {allocated} bytes for {slashes} slashes.");
        }
#endif

        [Theory]
        [InlineData("", null, false)]
        [InlineData("/", null, false)]
        [InlineData("////", null, false)]
        [InlineData("path/$first", null, false)]
        [InlineData("$first", null, false)]
        [InlineData("/$first/Rows", null, false)]
        [InlineData("///$first/Rows", null, false)]
        [InlineData("$First", null, true)]
        [InlineData("$", null, true)]
        [InlineData("$first?x", null, true)]
        [InlineData("http://example.test/odata/$first", "http://example.test/odata/", false)]
        [InlineData("http://other.test/$missing", "http://example.test/odata/", false)]
        [InlineData("http://example.test/$missing", null, false)]
        [InlineData("$metadata", null, true)]
        public void ReferencePrefixesRetainValidation(string text, string baseText, bool fails)
        {
            Uri uri = new Uri(text, text.StartsWith("http", StringComparison.Ordinal) ? UriKind.Absolute : UriKind.Relative);
            Uri baseUri = baseText == null ? null : new Uri(baseText);
            string[] dependencies = { "first" };
            if (fails)
            {
                ODataException error = Assert.Throws<ODataException>(() => ODataBatchUtils.ValidateReferenceUri(uri, dependencies, baseUri));
                Assert.Contains(text, error.Message);
                Assert.Contains("first", error.Message);
            }
            else
            {
                ODataBatchUtils.ValidateReferenceUri(uri, dependencies, baseUri);
            }
        }

        [Fact]
        public void ReferenceWithNullDependenciesRetainsOriginalDiagnostic()
        {
            Uri uri = new Uri("///$missing/Rows", UriKind.Relative);
            ODataException error = Assert.Throws<ODataException>(() => ODataBatchUtils.ValidateReferenceUri(uri, null, null));
            Assert.Equal(Strings.ODataBatchReader_ReferenceIdNotIncludedInDependsOn("missing", uri.OriginalString, "null"), error.Message);
        }

        [Theory]
        [InlineData("$first?query", "first?query")]
        [InlineData("///$first?query", "first?query")]
        [InlineData("$first#fragment", "first#fragment")]
        [InlineData("///$first(1)", "first(1)")]
        [InlineData("///$first%2FRows", "first%2FRows")]
        public void ReferenceIdsRetainEveryNonSlashCharacter(string text, string expectedReference)
        {
            var uri = new Uri(text, UriKind.Relative);
            string[] dependencies = { "first" };
            ODataException error = Assert.Throws<ODataException>(() => ODataBatchUtils.ValidateReferenceUri(uri, dependencies, null));
            Assert.Equal(Strings.ODataBatchReader_ReferenceIdNotIncludedInDependsOn(expectedReference, text, "first"), error.Message);
        }

        [Fact]
        public void ReferenceValidationUsesTheCurrentDependenciesWithoutChangingThem()
        {
            var uri = new Uri("///$first/Rows", UriKind.Relative);
            var dependencies = new List<string> { "first" };
            ODataBatchUtils.ValidateReferenceUri(uri, dependencies, null);
            Assert.Equal("first", Assert.Single(dependencies));
            dependencies.Clear();
            ODataException error = Assert.Throws<ODataException>(() => ODataBatchUtils.ValidateReferenceUri(uri, dependencies, null));
            Assert.Equal(Strings.ODataBatchReader_ReferenceIdNotIncludedInDependsOn("first", uri.OriginalString, ""), error.Message);
            Assert.Empty(dependencies);
            dependencies.Add("first");
            ODataBatchUtils.ValidateReferenceUri(uri, dependencies, null);
            Assert.Equal("first", Assert.Single(dependencies));
        }
    }
}
