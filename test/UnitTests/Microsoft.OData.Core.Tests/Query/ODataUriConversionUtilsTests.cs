//---------------------------------------------------------------------
// <copyright file="ODataUriConversionUtilsTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.OData.Edm;
using Xunit;

namespace Microsoft.OData.Tests.Query
{
    public class ODataUriConvesionUtilsTests
    {
        public static IEnumerable<object[]> AvailableCultures => CultureInfo.GetCultures(CultureTypes.AllCultures).Select(culture => new object[] { culture.Name });

        [Theory]
        [MemberData(nameof(AvailableCultures))]
        public void CoerceDoubleToDecimalUsesInvariantCulture(string cultureName)
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
                var cases = new (double Value, string Expected)[]
                {
                    (0D, "0"),
                    (-0D, "0"),
                    (0.1D, "0.1"),
                    (-0.1D, "-0.1"),
                    (1234567.89D, "1234567.89"),
                    (-1234567.89D, "-1234567.89"),
                    (1.2345678901234567D, "1.2345678901234567"),
                    (-1.2345678901234567D, "-1.2345678901234567"),
                    (123456789012345.67D, "123456789012345.67"),
                    (0.00012345678901234567D, "0.00012345678901234567"),
                    (1E-28D, "0.0000000000000000000000000001"),
                    (-1E-28D, "-0.0000000000000000000000000001"),
                    (1E-29D, "0"),
                    (-1E-29D, "0"),
                    (double.Epsilon, "0"),
                    (-double.Epsilon, "0"),
                    (1E28D, "10000000000000000000000000000"),
                    (-1E28D, "-10000000000000000000000000000"),
                    (7E28D, "70000000000000000000000000000"),
                    (-7E28D, "-70000000000000000000000000000"),
                    (Math.BitDecrement((double)decimal.MaxValue), "79228162514264300000000000000"),
                    (Math.BitIncrement((double)decimal.MinValue), "-79228162514264300000000000000")
                };

                foreach (var testCase in cases)
                {
                    object result = ODataUriConversionUtils.CoerceNumericType(testCase.Value, EdmCoreModel.Instance.GetPrimitiveType(EdmPrimitiveTypeKind.Decimal));

                    Assert.Equal(decimal.Parse(testCase.Expected, CultureInfo.InvariantCulture), Assert.IsType<decimal>(result));
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = originalCulture;
            }
        }

        [Theory]
        [MemberData(nameof(AvailableCultures))]
        public void CoerceDoubleToDecimalPreservesOverflowBehavior(string cultureName)
        {
            CultureInfo originalCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);

                foreach (double value in new[] { 7.922816251426434E28D, -7.922816251426434E28D, 1E29D, -1E29D, double.MaxValue, double.MinValue, double.PositiveInfinity, double.NegativeInfinity, double.NaN })
                {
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