//---------------------------------------------------------------------
// <copyright file="ODataUriConversionUtilsTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.OData.Edm;
using Xunit;

namespace Microsoft.OData.Tests.Query
{
    public class ODataUriConvesionUtilsTests
    {
        private static CultureInfo[] AvailableCultures => CultureInfo.GetCultures(CultureTypes.AllCultures);

        public static IEnumerable<object[]> DecimalBoundaryCases => new[]
        {
            new object[] { Math.BitDecrement((double)decimal.MaxValue), "79228162514264300000000000000" },
            new object[] { Math.BitIncrement((double)decimal.MinValue), "-79228162514264300000000000000" }
        };

        [Theory]
        [InlineData(0D, "0")]
        [InlineData(-0D, "-0")]
        [InlineData(0.1D, "0.1")]
        [InlineData(-0.1D, "-0.1")]
        [InlineData(1234567.89D, "1234567.89")]
        [InlineData(-1234567.89D, "-1234567.89")]
        [InlineData(1.2345678901234567D, "1.2345678901234567")]
        [InlineData(-1.2345678901234567D, "-1.2345678901234567")]
        [InlineData(123456789012345.67D, "123456789012345.67")]
        [InlineData(0.00012345678901234567D, "0.00012345678901234567")]
        [InlineData(1E-28D, "0.0000000000000000000000000001")]
        [InlineData(-1E-28D, "-0.0000000000000000000000000001")]
        [InlineData(1E-29D, "0")]
        [InlineData(-1E-29D, "0")]
        [InlineData(double.Epsilon, "0")]
        [InlineData(-double.Epsilon, "0")]
        [InlineData(1E28D, "10000000000000000000000000000")]
        [InlineData(-1E28D, "-10000000000000000000000000000")]
        [InlineData(7E28D, "70000000000000000000000000000")]
        [InlineData(-7E28D, "-70000000000000000000000000000")]
        [MemberData(nameof(DecimalBoundaryCases))]
        public void CoerceDoubleToDecimalUsesInvariantCulture(double value, string expected)
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                foreach (CultureInfo culture in AvailableCultures)
                {
                    CultureInfo.CurrentCulture = culture;

                    object result = ODataUriConversionUtils.CoerceNumericType(value, EdmCoreModel.Instance.GetPrimitiveType(EdmPrimitiveTypeKind.Decimal));

                    Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Assert.IsType<decimal>(result));
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [Theory]
        [InlineData(7.922816251426434E28D)]
        [InlineData(-7.922816251426434E28D)]
        [InlineData(1E29D)]
        [InlineData(-1E29D)]
        [InlineData(double.MaxValue)]
        [InlineData(double.MinValue)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        [InlineData(double.NaN)]
        public void CoerceDoubleToDecimalPreservesOverflowBehavior(double value)
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                foreach (CultureInfo culture in AvailableCultures)
                {
                    CultureInfo.CurrentCulture = culture;

                    Assert.Throws<OverflowException>(() => ODataUriConversionUtils.CoerceNumericType(value, EdmCoreModel.Instance.GetPrimitiveType(EdmPrimitiveTypeKind.Decimal)));
                }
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