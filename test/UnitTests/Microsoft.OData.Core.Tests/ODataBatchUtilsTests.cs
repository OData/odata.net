//---------------------------------------------------------------------
// <copyright file="ODataBatchUtilsTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Generic;
using Microsoft.OData.Core;
using Xunit;

namespace Microsoft.OData.Tests
{
    public class ODataBatchUtilsTests
    {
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
            Assert.Equal(Error.Format(SRResources.ODataBatchReader_ReferenceIdNotIncludedInDependsOn, "missing", uri.OriginalString, "null"), error.Message);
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
            Assert.Equal(Error.Format(SRResources.ODataBatchReader_ReferenceIdNotIncludedInDependsOn, expectedReference, text, "first"), error.Message);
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
            Assert.Equal(Error.Format(SRResources.ODataBatchReader_ReferenceIdNotIncludedInDependsOn, "first", uri.OriginalString, ""), error.Message);
            Assert.Empty(dependencies);
            dependencies.Add("first");
            ODataBatchUtils.ValidateReferenceUri(uri, dependencies, null);
            Assert.Equal("first", Assert.Single(dependencies));
        }

        [Theory]
        [InlineData(0, 0, 0, 0)]
        [InlineData(0, 0, 1, 1)]
        [InlineData(8, 4, 0, 8)]
        [InlineData(8, 4, 4, 8)]
        [InlineData(8, 4, 5, 16)]
        [InlineData(8, 8, 1, 16)]
        [InlineData(8, 8, 40, 48)]
        public void EnsureArraySizePreservesDataAndGrowsGeometrically(int capacity, int used, int additional, int expectedCapacity)
        {
            byte[] buffer = new byte[capacity];
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = (byte)(i + 1);
            }

            byte[] originalBuffer = buffer;
            ODataBatchUtils.EnsureArraySize(ref buffer, used, additional);

            Assert.Equal(expectedCapacity, buffer.Length);
            if (expectedCapacity == capacity)
            {
                Assert.Same(originalBuffer, buffer);
            }
            else
            {
                Assert.NotSame(originalBuffer, buffer);
                for (int i = used; i < buffer.Length; i++)
                {
                    Assert.Equal((byte)0, buffer[i]);
                }
            }

            for (int i = 0; i < used; i++)
            {
                Assert.Equal(originalBuffer[i], buffer[i]);
            }
        }

        [Fact]
        public void EnsureArraySizeRepeatedAppendsAllocateLinearTotalCapacity()
        {
            const int chunkSize = ODataBatchReaderStreamBuffer.BufferLength;
            const int totalSize = 128 * chunkSize;
            byte[] buffer = new byte[chunkSize];
            long totalAllocatedCapacity = buffer.Length;

            for (int used = 0; used < totalSize; used += chunkSize)
            {
                byte[] originalBuffer = buffer;
                ODataBatchUtils.EnsureArraySize(ref buffer, used, chunkSize);
                if (!ReferenceEquals(originalBuffer, buffer))
                {
                    totalAllocatedCapacity += buffer.Length;
                }

                buffer[used] = (byte)(used / chunkSize);
            }

            Assert.InRange(totalAllocatedCapacity, totalSize, 4L * totalSize);
            for (int used = 0; used < totalSize; used += chunkSize)
            {
                Assert.Equal((byte)(used / chunkSize), buffer[used]);
            }
        }

        [Theory]
        [InlineData(int.MaxValue)]
        [InlineData(0X7FFFFFC7)]
        public void EnsureArraySizeRejectsUnrepresentableCapacityWithoutChangingBuffer(int additional)
        {
            byte[] buffer = new byte[] { 42 };
            byte[] originalBuffer = buffer;

            Assert.Throws<OutOfMemoryException>(() => ODataBatchUtils.EnsureArraySize(ref buffer, 1, additional));

            Assert.Same(originalBuffer, buffer);
            Assert.Equal((byte)42, buffer[0]);
        }
    }
}
