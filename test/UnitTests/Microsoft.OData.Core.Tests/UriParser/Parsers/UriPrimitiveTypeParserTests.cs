//---------------------------------------------------------------------
// <copyright file="UriPrimitiveTypeParserTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using Microsoft.OData.UriParser;
using Microsoft.OData.Edm;
using Xunit;

namespace Microsoft.OData.Tests.UriParser.Parsers
{
    public class UriPrimitiveTypeParserTests
    {
        [Theory]
        [InlineData("''", "")]
        [InlineData("''''", "'")]
        [InlineData("'North''Bay'", "North'Bay")]
        [InlineData("'é😀''海'", "é😀'海")]
        public void StringLiteralsRetainExactDecodedText(string literal, string expected)
        {
            bool parsed = UriPrimitiveTypeParser.Instance.TryParseUriStringToType(literal, EdmCoreModel.Instance.GetString(false), out object value, out UriLiteralParsingException error);
            Assert.True(parsed);
            Assert.Null(error);
            Assert.Equal(expected, value);
            Assert.True(LiteralParser.ForKeys(false).TryParseLiteral(typeof(string), literal, out object key));
            Assert.Equal(expected, key);
        }

        [Theory]
        [InlineData("'North'Bay'")]
        [InlineData("'tail''")]
        [InlineData("\"NorthBay\"")]
        public void MalformedStringLiteralsRemainRejected(string literal)
        {
            bool parsed = UriPrimitiveTypeParser.Instance.TryParseUriStringToType(literal, EdmCoreModel.Instance.GetString(false), out object value, out UriLiteralParsingException error);
            Assert.False(parsed);
            Assert.Null(value);
            Assert.Null(error);
            Assert.False(LiteralParser.ForKeys(false).TryParseLiteral(typeof(string), literal, out object key));
            Assert.Null(key);
        }

        [Fact]
        public void InvalidDateTimeOffsetShouldReturnFalse()
        {
            object output;
            Assert.False(this.TryParseUriStringToPrimitiveType("Ct >dvDTrz", EdmCoreModel.Instance.GetDateTimeOffset(true), out output));
        }

        [Fact]
        public void InvalidDateShouldReturnFalse()
        {
            object output;
            Assert.False(this.TryParseUriStringToPrimitiveType("-1000-00-01", EdmCoreModel.Instance.GetDate(true), out output));
        }

        [Fact]
        public void InvalidTimeOfDayShouldReturnFalse()
        {
            object output;
            var list = new string[]
            {
                "1:5:20,0",
                "-20:3:40.900",
                "24:14:40.090"
            };
            foreach (var s in list)
            {
                Assert.False(this.TryParseUriStringToPrimitiveType(s, EdmCoreModel.Instance.GetTimeOfDay(true), out output));
            }
        }

        [Fact]
        public void TryUriStringToPrimitiveWithValidDurationLiteralShouldReturnValidTimeSpan()
        {
            object output;
            Assert.True(this.TryParseUriStringToPrimitiveType("duration'P1D'", EdmCoreModel.Instance.GetDuration(false /*isNullable*/), out output));
            Assert.Equal(output, new TimeSpan(1, 0, 0, 0));
        }

        [Fact]
        public void TryUriStringToPrimitiveWithInvalidDurationLiteralShouldReturnFalse()
        {
            object output;
            Assert.False(this.TryParseUriStringToPrimitiveType("duration'P1Y'", EdmCoreModel.Instance.GetDuration(false /*isNullable*/), out output));
        }

        [Fact]
        public void TryUriStringToPrimitiveWithOverflowingDurationLiteralShouldReturnFalse()
        {
            object output;
            Assert.False(this.TryParseUriStringToPrimitiveType("duration'P999999999D'", EdmCoreModel.Instance.GetDuration(false /*isNullable*/), out output));
        }

        [Fact]
        public void TryUriStringToPrimitiveWithUrlSafeBinaryLiteralShouldReturnByteArray()
        {
            object output;
            Assert.True(this.TryParseUriStringToPrimitiveType("binary'AAEA_w=='", EdmCoreModel.Instance.GetBinary(false), out output));
            Assert.Equal(new byte[] { 0x00, 0x01, 0x00, 0xff }, (byte[])output);
        }

        #region Private Methods

        private bool TryParseUriStringToPrimitiveType(string text, IEdmTypeReference targetType, out object targetValue)
        {
            UriLiteralParsingException exception;

            return UriPrimitiveTypeParser.Instance.TryParseUriStringToType(text, targetType, out targetValue, out exception);
        }

        #endregion

    }
}
