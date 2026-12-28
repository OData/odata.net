//---------------------------------------------------------------------
// <copyright file="ODataUriConversionUtilsTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Globalization;
using Microsoft.OData.Edm;
using Xunit;

namespace Microsoft.OData.Tests.Query
{
    public class ODataUriConvesionUtilsTests
    {
        [Theory]
        [InlineData("de-DE", 1234567.89, "1234567.89")]
        [InlineData("de-DE", -1234567.89, "-1234567.89")]
        [InlineData("de-DE", 1.2345678901234567, "1.2345678901234567")]
        [InlineData("fr-FR", 1.2345678901234567, "1.2345678901234567")]
        [InlineData("en-US", 1.2345678901234567, "1.2345678901234567")]
        public void CoerceDoubleToDecimalUsesInvariantCulture(string cultureName, double value, string expected)
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

                object result = ODataUriConversionUtils.CoerceNumericType(value, EdmCoreModel.Instance.GetPrimitiveType(EdmPrimitiveTypeKind.Decimal));

                Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Assert.IsType<decimal>(result));
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [Theory]
        [InlineData(1e+100, "1E+100")]
        [InlineData(-1e+100, "-1E+100")]
        [InlineData(1e-100, "1E-100")]
        [InlineData(-1e-100, "-1E-100")]
        [InlineData(double.PositiveInfinity, "INF")]
        [InlineData(double.NegativeInfinity, "-INF")]
        [InlineData(double.NaN, "NaN")]
        [InlineData(12.345, "12.345")]
        [InlineData(-12.345, "-12.345")]
        [InlineData(100D, "100.0")] // DoubleLiteralShouldHaveDecimalPointForWholeNumber
        [InlineData(-100D, "-100.0")] // DoubleLiteralShouldHaveDecimalPointForWholeNumber
        public void ConvertToUriPrimitiveLiteralUsingPrimitiveValueWorks(object value, string expect)
        {
            string actual = ODataUriConversionUtils.ConvertToUriPrimitiveLiteral(value, ODataVersion.V4);
            Assert.Equal(expect, actual);
        }
    }
}