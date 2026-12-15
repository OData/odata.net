//---------------------------------------------------------------------
// <copyright file="UriParserHelperTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using Microsoft.OData.UriParser;
using Xunit;

namespace Microsoft.OData.Tests.UriParser.Parsers
{
    public class UriParserHelperTests
    {
        [Theory]
        [InlineData("''", "")]
        [InlineData("''''", "'")]
        [InlineData("'North''Bay'", "North'Bay")]
        [InlineData("'é😀''海'", "é😀'海")]
        [InlineData("'abc'", "abc")]
        [InlineData("''''''", "''")]
        [InlineData("'''a'''", "'a'")]
        [InlineData("'a''''b''c'''", "a''b'c'")]
        public void RemoveQuotesDecodesDoubledQuotes(string input, string expected)
        {
            string value = input;
            Assert.True(UriParserHelper.TryRemoveQuotes(ref value));
            Assert.Equal(expected, value);
            Assert.Equal(expected, UriParserHelper.RemoveQuotes(input));
        }

        [Theory]
        [InlineData("")]
        [InlineData("'")]
        [InlineData("abc")]
        [InlineData("\"abc\"")]
        [InlineData("'a'b'")]
        [InlineData("'abc''")]
        [InlineData("'a''b'c'")]
        public void TryRemoveQuotesPreservesInputOnFailure(string input)
        {
            string value = input;
            Assert.False(UriParserHelper.TryRemoveQuotes(ref value));
            Assert.Same(input, value);
        }

        [Theory]
        [InlineData(512)]
        [InlineData(1024)]
        [InlineData(2048)]
        public void TryRemoveQuotesPreservesLongInputOnFailure(int pairs)
        {
            string input = "'" + new string('\'', pairs * 2) + "tail''";
            string value = input;
            Assert.False(UriParserHelper.TryRemoveQuotes(ref value));
            long before = GC.GetAllocatedBytesForCurrentThread();
            bool success = UriParserHelper.TryRemoveQuotes(ref value);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.False(success);
            Assert.Same(input, value);
            Assert.True(allocated <= 4096, $"Allocated {allocated} bytes while rejecting {pairs} pairs.");
        }

        [Theory]
        [InlineData(512, true)]
        [InlineData(1024, true)]
        [InlineData(2048, true)]
        [InlineData(512, false)]
        [InlineData(1024, false)]
        [InlineData(2048, false)]
        public void QuoteDecodingAllocatesOneResult(int pairs, bool tryRemove)
        {
            string input = "'" + new string('\'', pairs * 2) + "'";
            string warm = input;
            UriParserHelper.TryRemoveQuotes(ref warm);
            UriParserHelper.RemoveQuotes(input);
            string result = input;
            bool success = true;
            long before = GC.GetAllocatedBytesForCurrentThread();
            if (tryRemove)
            {
                success = UriParserHelper.TryRemoveQuotes(ref result);
            }
            else
            {
                result = UriParserHelper.RemoveQuotes(input);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(success);
            Assert.Equal(new string('\'', pairs), result);
            Assert.True(allocated <= 4L * input.Length + 4096, $"Allocated {allocated} bytes for {input.Length} characters.");
        }

#if !DEBUG
        [Fact]
        public void NullQuoteInputRetainsPreconditionException()
        {
            string value = null;
            Assert.Throws<NullReferenceException>(() => UriParserHelper.TryRemoveQuotes(ref value));
            Assert.Null(value);
            Assert.Throws<NullReferenceException>(() => UriParserHelper.RemoveQuotes(null));
        }

        [Theory]
        [InlineData("'a'b'", "ab")]
        [InlineData("'a'b'c'", "abc")]
        public void RemoveQuotesRetainsUncheckedReleasePairSkipping(string input, string expected)
        {
            Assert.Equal(expected, UriParserHelper.RemoveQuotes(input));
        }

        [Fact]
        public void RemoveQuotesRetainsUncheckedTrailingQuoteError()
        {
            ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() => UriParserHelper.RemoveQuotes("'tail''"));
            Assert.Equal("startIndex", error.ParamName);
        }
#endif
    }
}
