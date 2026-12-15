//---------------------------------------------------------------------
// <copyright file="UriPathLookaheadTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.UriParser;

namespace Microsoft.OData.Core.E2E.Tests.UriPathLookahead;

public class UriPathLookaheadTests : EndToEndTestBase<UriPathLookaheadTests.TestsStartup>
{
    public class TestsStartup : TestStartupBase
    {
        public override void ConfigureServices(IServiceCollection services)
        {
            ODataConventionModelBuilder builder = new ODataConventionModelBuilder();
            builder.EntitySet<LookaheadItem>("LookaheadItems");
            services.ConfigureControllers(typeof(UriPathLookaheadController), typeof(LookaheadItemsController));
            services.AddControllers().AddOData(options => options.AddRouteComponents("odata", builder.GetEdmModel()));
        }
    }

    public UriPathLookaheadTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
    }

    [Theory]
    [InlineData("One('a/b')/Two", new[] { "One('a/b')", "Two" })]
    [InlineData("One%28%27a/b%27%29/Two", new[] { "One('a/b')", "Two" })]
    [InlineData("One(('a/b')/Two", new[] { "One(('a/b')", "Two" })]
    [InlineData("One(/Two('a/b')/Three", new[] { "One(", "Two('a/b')", "Three" })]
    [InlineData("One%28%28%28", new[] { "One(((" })]
    public async Task HttpRequest_PreservesEncodedPathSegmentation(string path, string[] expected)
    {
        using var response = await Client.GetAsync("path-lookahead/" + path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected, await response.Content.ReadFromJsonAsync<string[]>());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(256, false)]
    [InlineData(256, true)]
    public async Task HttpRequest_PreservesSegmentationAfterConsumedPrefixes(int prefixLength, bool encoded)
    {
        string prefix = new string('a', prefixLength);
        string path = prefix + (encoded ? "One%28/Two%28%27a/b%27%29/Three%28%28%28" : "One(/Two('a/b')/Three(((");

        using var response = await Client.GetAsync("path-lookahead/" + path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { prefix + "One(", "Two('a/b')", "Three(((" }, await response.Content.ReadFromJsonAsync<string[]>());
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(8, true)]
    [InlineData(4096, false)]
    [InlineData(4096, true)]
    public async Task HttpRequest_AvoidsLookaheadTablesForSingleOpening(int suffixLength, bool encoded)
    {
        string suffix = new string('a', suffixLength);
        string fallbackPath = (encoded ? "One%28" : "One(") + suffix;
        string controlPath = (encoded ? "One%28%29" : "OneX") + suffix;

        using HttpResponseMessage fallbackResponse = await Client.GetAsync("path-lookahead/" + fallbackPath);
        using HttpResponseMessage controlResponse = await Client.GetAsync("path-lookahead/" + controlPath);

        Assert.Equal(HttpStatusCode.OK, fallbackResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, controlResponse.StatusCode);
        Assert.Equal(new[] { "One(" + suffix }, await fallbackResponse.Content.ReadFromJsonAsync<string[]>());
        Assert.Equal(new[] { (encoded ? "One()" : "OneX") + suffix }, await controlResponse.Content.ReadFromJsonAsync<string[]>());

        long fallbackAllocations = long.Parse(fallbackResponse.Headers.GetValues("OData-Parser-Allocated-Bytes").Single(), CultureInfo.InvariantCulture);
        long controlAllocations = long.Parse(controlResponse.Headers.GetValues("OData-Parser-Allocated-Bytes").Single(), CultureInfo.InvariantCulture);
        Assert.True(fallbackAllocations <= controlAllocations + 1024, $"Expected comparable single-opening allocations, but fallback and control requests allocated {fallbackAllocations} and {controlAllocations} parser bytes.");
    }

    [Theory]
    [InlineData("odata/LookaheadItems", HttpStatusCode.OK)]
    [InlineData("odata/LookaheadItems(1)", HttpStatusCode.OK)]
    [InlineData("odata/LookaheadItems(((", HttpStatusCode.NotFound)]
    [InlineData("odata/LookaheadItems%28%28%28", HttpStatusCode.NotFound)]
    public async Task ODataRouting_PreservesMatchedAndUnmatchedPaths(string path, HttpStatusCode expected)
    {
        using var response = await Client.GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.OK)
        {
            Assert.Contains("\"Id\":1", await response.Content.ReadAsStringAsync());
        }
    }
}

public class LookaheadItem
{
    public int Id { get; set; }
}

public class LookaheadItemsController : ODataController
{
    public IActionResult Get() => Ok(new[] { new LookaheadItem { Id = 1 } });

    public IActionResult Get(int key) => Ok(new LookaheadItem { Id = key });
}

public class UriPathLookaheadController : ControllerBase
{
    [HttpGet("path-lookahead/{**path}")]
    public IActionResult Get()
    {
        Uri fullUri = new Uri(Request.GetEncodedUrl());
        Uri baseUri = new Uri($"{Request.Scheme}://{Request.Host}{Request.PathBase}/path-lookahead/");
        UriPathParser parser = new UriPathParser(new ODataUriParserSettings());
        parser.ParsePathIntoSegments(fullUri, baseUri);

        long beforeParse = GC.GetAllocatedBytesForCurrentThread();
        ICollection<string> segments = parser.ParsePathIntoSegments(fullUri, baseUri);
        long parserAllocations = GC.GetAllocatedBytesForCurrentThread() - beforeParse;

        Response.Headers["OData-Parser-Allocated-Bytes"] = parserAllocations.ToString(CultureInfo.InvariantCulture);
        return Ok(segments);
    }
}
