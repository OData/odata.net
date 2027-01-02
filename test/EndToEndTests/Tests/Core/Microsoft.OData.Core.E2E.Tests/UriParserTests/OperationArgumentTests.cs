//---------------------------------------------------------------------
// <copyright file="OperationArgumentTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Formatter;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.E2E.TestCommon.Common;
using Microsoft.OData.ModelBuilder;

namespace Microsoft.OData.Core.E2E.Tests.UriParserTests;

public class OperationArgumentTests : EndToEndTestBase<OperationArgumentTests.TestsStartup>
{
    public OperationArgumentTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
        Factory.Server.AllowSynchronousIO = false;
    }

    public class TestsStartup : TestStartupBase
    {
        public override void ConfigureServices(IServiceCollection services)
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<OperationResult>("Results").EntityType.HasKey(result => result.ID);
            builder.Function("Find").ReturnsCollectionFromEntitySet<OperationResult>("Results").Parameter<Color>("color");
            builder.Function("Collect").ReturnsCollectionFromEntitySet<OperationResult>("Results").CollectionParameter<Color>("colors");
            var check = builder.Function("Check");
            check.Returns<bool>();
            check.CollectionParameter<Color>("a");
            check.CollectionParameter<Shade>("b");
            var same = builder.Function("Same");
            same.Returns<bool>();
            same.CollectionParameter<Color>("a");
            same.CollectionParameter<Color>("b");
            services.ConfigureControllers(typeof(OperationsController));
            services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("odata", builder.GetEdmModel()));
        }
    }

    [Flags]
    public enum Color
    {
        Red = 1,
        Blue = 2
    }

    [Flags]
    public enum Shade
    {
        Red = 1,
        Blue = 2
    }

    public class OperationResult
    {
        public int ID { get; set; }
        public int Value { get; set; }
        public string Name { get; set; } = "";
    }

    public class OperationsController : ODataController
    {
        [EnableQuery]
        [HttpGet("odata/Find(color={color})")]
        public IQueryable<OperationResult> Find([FromODataUri] Color color)
        {
            return new[]
            {
                new OperationResult { ID = 1, Value = (int)color, Name = "first" },
                new OperationResult { ID = 2, Value = (int)color, Name = "second" }
            }.AsQueryable();
        }

        [EnableQuery]
        [HttpGet("odata/Collect(colors={colors})")]
        public IActionResult Collect([FromODataUri] IEnumerable<Color> colors)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest();
            }

            return Ok(colors.Select((color, index) => new OperationResult { ID = index + 1, Value = (int)color, Name = color.ToString() }).AsQueryable());
        }

        [HttpGet("odata/Check(a={a},b={b})")]
        public IActionResult Check([FromODataUri] IEnumerable<Color> a, [FromODataUri] IEnumerable<Shade> b)
        {
            return Ok(a.Select(value => (int)value).SequenceEqual(b.Select(value => (int)value)));
        }

        [HttpGet("odata/Same(a={a},b={b})")]
        public IActionResult Same([FromODataUri] IEnumerable<Color> a, [FromODataUri] IEnumerable<Color> b)
        {
            return Ok(a.SequenceEqual(b));
        }
    }

    [Theory]
    [InlineData("Find(color='Red,Blue')", 3)]
    [InlineData("Find(color=@color)?@color='Red,Blue'", 3)]
    [InlineData("Find(color='Red,Red')", 1)]
    public async Task FlagsReachTheControllerAndQueryProjectionAsync(string path, int expected)
    {
        using var minimalResponse = await Client.GetAsync("odata/" + path);
        string minimalBody = await minimalResponse.Content.ReadAsStringAsync();
        Assert.True(minimalResponse.StatusCode == HttpStatusCode.OK, minimalBody);
        using var minimal = JsonDocument.Parse(minimalBody);
        Assert.Equal(2, minimal.RootElement.GetProperty("value").GetArrayLength());
        Assert.Equal(expected, minimal.RootElement.GetProperty("value")[0].GetProperty("Value").GetInt32());

        string separator = path.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        using var response = await Client.GetAsync("odata/" + path + separator + "$filter=ID gt 0&$orderby=ID desc&$top=1&$count=true&$select=ID,Value");
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(2, document.RootElement.GetProperty("@odata.count").GetInt32());
        var result = Assert.Single(document.RootElement.GetProperty("value").EnumerateArray());
        Assert.Equal(2, result.GetProperty("ID").GetInt32());
        Assert.Equal(expected, result.GetProperty("Value").GetInt32());
        Assert.False(result.TryGetProperty("Name", out _));

        using var filteredResponse = await Client.GetAsync("odata/" + path + separator + "$filter=ID eq 1&$count=true&$select=ID,Value");
        string filteredBody = await filteredResponse.Content.ReadAsStringAsync();
        Assert.True(filteredResponse.StatusCode == HttpStatusCode.OK, filteredBody);
        using var filteredDocument = JsonDocument.Parse(filteredBody);
        Assert.Equal(1, filteredDocument.RootElement.GetProperty("@odata.count").GetInt32());
        var filteredResult = Assert.Single(filteredDocument.RootElement.GetProperty("value").EnumerateArray());
        Assert.Equal(1, filteredResult.GetProperty("ID").GetInt32());
        Assert.Equal(expected, filteredResult.GetProperty("Value").GetInt32());
        Assert.False(filteredResult.TryGetProperty("Name", out _));
    }

    [Theory]
    [InlineData("Collect(colors=['Red,Blue','Blue','Red,Blue'])")]
    [InlineData("Collect(colors=@colors)?@colors=['Red,Blue','Blue','Red,Blue']")]
    public async Task FlagCollectionsPreserveItemBoundariesOrderAndDuplicatesAsync(string path)
    {
        using var response = await Client.GetAsync("odata/" + path);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        var values = document.RootElement.GetProperty("value").EnumerateArray().ToArray();
        Assert.Equal(new[] { 1, 2, 3 }, values.Select(value => value.GetProperty("ID").GetInt32()));
        Assert.Equal(new[] { 3, 2, 3 }, values.Select(value => value.GetProperty("Value").GetInt32()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(128)]
    public async Task BoundedFlagCollectionsReachTheControllerAsync(int count)
    {
        string literal = "[" + string.Join(",", Enumerable.Repeat("'Red,Blue'", count)) + "]";
        using var response = await Client.GetAsync("odata/Collect(colors=@colors)?@colors=" + Uri.EscapeDataString(literal));
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        var values = document.RootElement.GetProperty("value").EnumerateArray().ToArray();
        Assert.Equal(count, values.Length);
        Assert.Equal(Enumerable.Range(1, count), values.Select(value => value.GetProperty("ID").GetInt32()));
        Assert.All(values, value => Assert.Equal(3, value.GetProperty("Value").GetInt32()));
    }

    [Theory]
    [InlineData("['Red']", "['Red']", true)]
    [InlineData("['Red']", "['Blue']", false)]
    [InlineData("[]", "[]", true)]
    public async Task DistinctAliasesBindIndependentlyAndDoNotLeakAcrossRequestsAsync(string first, string second, bool expected)
    {
        using var response = await Client.GetAsync("odata/Check(a=@x,b=@y)?@x=" + first + "&@y=" + second);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(expected, document.RootElement.GetProperty("value").GetBoolean());

        using var validResponse = await Client.GetAsync("odata/Check(a=@x,b=@y)?@x=['Blue']&@y=['Red']");
        string validBody = await validResponse.Content.ReadAsStringAsync();
        Assert.True(validResponse.StatusCode == HttpStatusCode.OK, validBody);
        using var valid = JsonDocument.Parse(validBody);
        Assert.False(valid.RootElement.GetProperty("value").GetBoolean());
    }

    [Theory]
    [InlineData("Same(a=@x,b=@x)?@x=['Red,Blue']")]
    [InlineData("Same(a=@x,b=@y)?@x=['Red']&@y=@x")]
    [InlineData("Same(a=@x,b=@x)?@x=[]")]
    public async Task CompatibleCollectionAliasReuseReachesTheControllerAsync(string path)
    {
        using var response = await Client.GetAsync("odata/" + path);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        Assert.True(document.RootElement.GetProperty("value").GetBoolean());
    }

    [Theory]
    [InlineData("Find(color='Red,Unknown')", HttpStatusCode.NotFound)]
    [InlineData("Find(color='')", HttpStatusCode.NotFound)]
    [InlineData("Collect(colors=['Red','Blue,Unknown'])", HttpStatusCode.BadRequest)]
    [InlineData("Collect(colors=@colors)?@colors=['Red',]", HttpStatusCode.NotFound)]
    public async Task InvalidOperationArgumentDoesNotAffectTheNextRequestAsync(string path, HttpStatusCode expectedStatus)
    {
        using var invalidResponse = await Client.GetAsync("odata/" + path);
        Assert.Equal(expectedStatus, invalidResponse.StatusCode);
        using var response = await Client.GetAsync("odata/Collect(colors=@colors)?@colors=['Red,Blue','Blue']");
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(new[] { 3, 2 }, document.RootElement.GetProperty("value").EnumerateArray().Select(value => value.GetProperty("Value").GetInt32()));
    }
}
