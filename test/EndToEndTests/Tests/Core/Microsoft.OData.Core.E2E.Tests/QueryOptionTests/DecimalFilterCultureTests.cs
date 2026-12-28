//---------------------------------------------------------------------
// <copyright file="DecimalFilterCultureTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.ModelBuilder;

namespace Microsoft.OData.Core.E2E.Tests.QueryOptionTests;

public class DecimalFilterCultureTests : EndToEndTestBase<DecimalFilterCultureTests.TestsStartup>
{
    public DecimalFilterCultureTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
    }

    public static IEnumerable<object[]> AvailableCultures => CultureInfo.GetCultures(CultureTypes.AllCultures).Select(culture => new object[] { culture.Name });

    public class TestsStartup : TestStartupBase
    {
        public override void ConfigureServices(IServiceCollection services)
        {
            services.ConfigureControllers(typeof(DecimalProductsController), typeof(MetadataController));
            services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<DecimalProduct>("DecimalProducts");
            services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("odata", builder.GetEdmModel()));
        }

        protected override void ConfigureBeforeRouting(IApplicationBuilder app, IWebHostEnvironment env)
        {
            var cultures = CultureInfo.GetCultures(CultureTypes.AllCultures);
            app.UseRequestLocalization(new RequestLocalizationOptions
            {
                DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture),
                SupportedCultures = cultures,
                SupportedUICultures = cultures,
                RequestCultureProviders = new List<IRequestCultureProvider> { new AcceptLanguageHeaderRequestCultureProvider() }
            });
            app.Use(async (context, next) =>
            {
                context.Response.Headers["X-Test-Culture"] = CultureInfo.CurrentCulture.Name.Length == 0 ? "(invariant)" : CultureInfo.CurrentCulture.Name;
                await next(context);
            });
        }
    }

    public class DecimalProduct
    {
        public int Id { get; set; }
        public decimal Price { get; set; }
    }

    public class DecimalProductsController : ODataController
    {
        [EnableQuery]
        [HttpGet("odata/DecimalProducts")]
        public IActionResult Get()
        {
            return Ok(new[]
            {
                new DecimalProduct { Id = 1, Price = 1234567.89m },
                new DecimalProduct { Id = 2, Price = -1234567.89m },
                new DecimalProduct { Id = 3, Price = 1.2345678901234567m },
                new DecimalProduct { Id = 4, Price = -1.2345678901234567m },
                new DecimalProduct { Id = 5, Price = 0.00012345678901234567m },
                new DecimalProduct { Id = 6, Price = 0.0000000000000000000000000001m },
                new DecimalProduct { Id = 7, Price = 0m },
                new DecimalProduct { Id = 8, Price = 70000000000000000000000000000m },
                new DecimalProduct { Id = 9, Price = 123456789m },
                new DecimalProduct { Id = 10, Price = 79228162514264300000000000000m },
                new DecimalProduct { Id = 11, Price = -79228162514264300000000000000m }
            }.AsQueryable());
        }
    }

    [Theory]
    [MemberData(nameof(AvailableCultures))]
    public async Task DecimalFiltersReturnExactMatchingValuesAcrossCultures(string cultureName)
    {
        var cases = new (string Literal, int Id, decimal Expected)[]
        {
            ("1234567.89", 1, 1234567.89m),
            ("-1234567.89", 2, -1234567.89m),
            ("1.2345678901234567", 3, 1.2345678901234567m),
            ("-1.2345678901234567", 4, -1.2345678901234567m),
            ("0.00012345678901234567", 5, 0.00012345678901234567m),
            ("1E-28D", 6, 0.0000000000000000000000000001m),
            ("-0.0", 7, 0m),
            ("7E+28D", 8, 70000000000000000000000000000m),
            (Math.BitDecrement((double)decimal.MaxValue).ToString("R", CultureInfo.InvariantCulture) + "D", 10, 79228162514264300000000000000m),
            (Math.BitIncrement((double)decimal.MinValue).ToString("R", CultureInfo.InvariantCulture) + "D", 11, -79228162514264300000000000000m)
        };

        foreach (var testCase in cases)
        {
            foreach (string options in new[] { "", "&$select=Id,Price&$orderby=Id&$count=true" })
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "odata/DecimalProducts?$filter=" + Uri.EscapeDataString("Price eq " + testCase.Literal) + options);
                if (cultureName.Length > 0)
                {
                    request.Headers.AcceptLanguage.ParseAdd(cultureName);
                }

                using var response = await Client.SendAsync(request);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(cultureName.Length == 0 ? "(invariant)" : cultureName, Assert.Single(response.Headers.GetValues("X-Test-Culture")));
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var product = Assert.Single(document.RootElement.GetProperty("value").EnumerateArray());
                Assert.Equal(testCase.Id, product.GetProperty("Id").GetInt32());
                Assert.Equal(testCase.Expected, product.GetProperty("Price").GetDecimal());
                if (options.Length > 0)
                {
                    Assert.Equal(1, document.RootElement.GetProperty("@odata.count").GetInt64());
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(AvailableCultures))]
    public async Task OutOfRangeDecimalFiltersPreserveOverflowBehaviorWithoutLeakingCulture(string cultureName)
    {
        foreach (string literal in new[] { "7.922816251426434E+28D", "-7.922816251426434E+28D", "1E+29D", "-1E+29D", "1.7976931348623157E+308D", "-1.7976931348623157E+308D", "1E+309D", "-1E+309D", "INF", "-INF", "NaN" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "odata/DecimalProducts?$filter=" + Uri.EscapeDataString("Price eq " + literal));
            if (cultureName.Length > 0)
            {
                request.Headers.AcceptLanguage.ParseAdd(cultureName);
            }

            // This host does not translate OverflowException; TestServer propagates it to the caller.
            await Assert.ThrowsAsync<OverflowException>(() => Client.SendAsync(request));
        }

        using var recoveryResponse = await Client.GetAsync("odata/DecimalProducts?$filter=Price%20eq%201234567.89");
        Assert.Equal(HttpStatusCode.OK, recoveryResponse.StatusCode);
        Assert.Equal("(invariant)", Assert.Single(recoveryResponse.Headers.GetValues("X-Test-Culture")));
        using var recoveryDocument = JsonDocument.Parse(await recoveryResponse.Content.ReadAsStringAsync());
        var recoveredProduct = Assert.Single(recoveryDocument.RootElement.GetProperty("value").EnumerateArray());
        Assert.Equal(1, recoveredProduct.GetProperty("Id").GetInt32());
        Assert.Equal(1234567.89m, recoveredProduct.GetProperty("Price").GetDecimal());
    }

    [Theory]
    [MemberData(nameof(AvailableCultures))]
    public async Task LocalizedDecimalFiltersReturnBadRequestWithoutLeakingCulture(string cultureName)
    {
        foreach (string literal in new[] { "1234567,89", "1.234.567,89", "1 234 567,89" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "odata/DecimalProducts?$filter=" + Uri.EscapeDataString("Price eq " + literal));
            if (cultureName.Length > 0)
            {
                request.Headers.AcceptLanguage.ParseAdd(cultureName);
            }

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(cultureName.Length == 0 ? "(invariant)" : cultureName, Assert.Single(response.Headers.GetValues("X-Test-Culture")));
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("error").GetProperty("message").GetString()));
        }

        using var recoveryResponse = await Client.GetAsync("odata/DecimalProducts?$filter=Price%20eq%201234567.89");
        Assert.Equal(HttpStatusCode.OK, recoveryResponse.StatusCode);
        Assert.Equal("(invariant)", Assert.Single(recoveryResponse.Headers.GetValues("X-Test-Culture")));
        using var recoveryDocument = JsonDocument.Parse(await recoveryResponse.Content.ReadAsStringAsync());
        var recoveredProduct = Assert.Single(recoveryDocument.RootElement.GetProperty("value").EnumerateArray());
        Assert.Equal(1, recoveredProduct.GetProperty("Id").GetInt32());
        Assert.Equal(1234567.89m, recoveredProduct.GetProperty("Price").GetDecimal());
    }
}
