//---------------------------------------------------------------------
// <copyright file="UriPathLiteralTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.UriParser;

namespace Microsoft.OData.Core.E2E.Tests.UriPathLiterals;

public class UriPathLiteralTests : IAsyncLifetime
{
    private WebApplication? application;

    private HttpClient Client { get; set; } = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        var modelBuilder = new ODataConventionModelBuilder();
        modelBuilder.EntitySet<PathLiteralPerson>("People");
        modelBuilder.EntitySet<PathLiteralPair>("Pairs").EntityType.HasKey(pair => pair.Id).HasKey(pair => pair.Tenant);
        modelBuilder.Function("Find").Returns<string>().Parameter<string>("value");
        IEdmModel model = modelBuilder.GetEdmModel();
        builder.Services.ConfigureControllers(typeof(UriPathLiteralController));
        builder.Services.AddControllers().AddOData(options => options.AddRouteComponents("odata", model));
        builder.Services.AddSingleton(model);
        this.application = builder.Build();
        this.application.UseRouting();
        this.application.MapControllers();
        await this.application.StartAsync();
        var server = this.application.Services.GetRequiredService<IServer>();
        string address = Assert.Single(server.Features.Get<IServerAddressesFeature>()!.Addresses);
        this.Client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        this.Client?.Dispose();
        if (this.application != null)
        {
            await this.application.StopAsync();
            await this.application.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("default", "People('a/b')", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "People('a/b')", HttpStatusCode.BadRequest, null)]
    [InlineData("default", "People%28%27a/b%27%29", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "People%28%27a/b%27%29", HttpStatusCode.BadRequest, null)]
    [InlineData("default", "People('a%2Fb')", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "People('a%2Fb')", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "People(Id='a%2fb')", HttpStatusCode.OK, "a/b")]
    [InlineData("default", "People('a%252Fb')", HttpStatusCode.OK, "a%2Fb")]
    [InlineData("strict", "People('a%252Fb')", HttpStatusCode.OK, "a%2Fb")]
    [InlineData("strict", "People('O%27%27Neil%2FJack')/Name", HttpStatusCode.OK, "O'Neil/Jack")]
    [InlineData("strict", "People('a%2Fb')?$filter=Id%20eq%20'a/b'", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "People/a%2Fb", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "People/a/b", HttpStatusCode.BadRequest, null)]
    [InlineData("strict", "People('a%2Fb')/Friends('c%2Fd')", HttpStatusCode.OK, "c/d")]
    [InlineData("default", "People('a/b')/Friends('c/d')", HttpStatusCode.OK, "c/d")]
    [InlineData("default", "People('a/b", HttpStatusCode.BadRequest, null)]
    [InlineData("strict", "People('a/b", HttpStatusCode.BadRequest, null)]
    public async Task HttpRequest_ParsesKeyUsingConfiguredMode(string mode, string path, HttpStatusCode expectedStatus, string? expectedKey)
    {
        using var response = await Client.GetAsync("path-literals/" + mode + "/" + path);

        Assert.Equal(expectedStatus, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.NotNull(result);
        if (expectedKey == null)
        {
            Assert.False(string.IsNullOrEmpty(result["error"]));
        }
        else
        {
            Assert.Equal(expectedKey, result["Id"]);
        }
    }

    [Theory]
    [InlineData("default", "a/b", HttpStatusCode.OK)]
    [InlineData("strict", "a/b", HttpStatusCode.BadRequest)]
    [InlineData("default", "a%2Fb", HttpStatusCode.OK)]
    [InlineData("strict", "a%2Fb", HttpStatusCode.OK)]
    public async Task HttpRequest_ParsesCompositeKeyUsingConfiguredMode(string mode, string key, HttpStatusCode expectedStatus)
    {
        using var response = await Client.GetAsync($"path-literals/{mode}/Pairs(Id='{key}',Tenant='c%2Fd')");

        Assert.Equal(expectedStatus, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.NotNull(result);
        if (expectedStatus == HttpStatusCode.OK)
        {
            Assert.Equal("a/b", result["Id"]);
            Assert.Equal("c/d", result["Tenant"]);
        }
        else
        {
            Assert.False(string.IsNullOrEmpty(result["error"]));
        }
    }

    [Theory]
    [InlineData("default", "a/b", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "a/b", HttpStatusCode.BadRequest, null)]
    [InlineData("default", "a%2Fb", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "a%2fb", HttpStatusCode.OK, "a/b")]
    [InlineData("strict", "a%252Fb", HttpStatusCode.OK, "a%2Fb")]
    public async Task HttpRequest_ParsesFunctionArgumentUsingConfiguredMode(string mode, string argument, HttpStatusCode expectedStatus, string? expectedValue)
    {
        using var response = await Client.GetAsync($"path-literals/{mode}/Find(value='{argument}')");

        Assert.Equal(expectedStatus, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.NotNull(result);
        Assert.Equal(expectedValue == null ? "error" : "value", Assert.Single(result).Key);
        if (expectedValue != null)
        {
            Assert.Equal(expectedValue, result["value"]);
        }
    }
}

public class PathLiteralPerson
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public List<PathLiteralPerson> Friends { get; set; } = new List<PathLiteralPerson>();
}

public class PathLiteralPair
{
    public string Id { get; set; } = string.Empty;

    public string Tenant { get; set; } = string.Empty;
}

public class UriPathLiteralController : ControllerBase
{
    private readonly IEdmModel model;

    public UriPathLiteralController(IEdmModel model)
    {
        this.model = model;
    }

    [HttpGet("path-literals/{mode}/{**path}")]
    public IActionResult Get(string mode)
    {
        string rawTarget = HttpContext.Features.Get<IHttpRequestFeature>()?.RawTarget ?? throw new InvalidOperationException("The test server must supply the raw request target.");
        var fullUri = new Uri(new Uri($"{Request.Scheme}://{Request.Host}"), rawTarget);
        var baseUri = new Uri($"{Request.Scheme}://{Request.Host}{Request.PathBase}/path-literals/{mode}/");
        var parser = new ODataUriParser(this.model, baseUri, fullUri);
        if (mode == "strict")
        {
            parser.Settings.AllowUnencodedSlashesInPathLiterals = false;
        }

        try
        {
            ODataPath path = parser.ParsePath();
            parser.ParseFilter();
            if (path.LastSegment is OperationImportSegment operation)
            {
                var argument = (ConstantNode)Assert.Single(operation.Parameters).Value;
                return Ok(new Dictionary<string, object?> { ["value"] = argument.Value });
            }

            var key = path.OfType<KeySegment>().Last();
            return Ok(key.Keys.ToDictionary(value => value.Key, value => value.Value));
        }
        catch (ODataException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }
}
