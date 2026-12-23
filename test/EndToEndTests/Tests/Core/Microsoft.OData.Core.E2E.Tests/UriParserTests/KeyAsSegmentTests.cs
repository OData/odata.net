//---------------------------------------------------------------------
// <copyright file="KeyAsSegmentTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;

namespace Microsoft.OData.Core.E2E.Tests.UriParserTests;

public class KeyAsSegmentTests : EndToEndTestBase<KeyAsSegmentTests.TestsStartup>
{
    public KeyAsSegmentTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
        Factory.Server.AllowSynchronousIO = false;
    }

    public class TestsStartup : TestStartupBase
    {
        public const int FilterLimit = 64;

        public override void ConfigureServices(IServiceCollection services)
        {
            services.AddHttpClient();
        }

        public override void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            var model = new EdmModel();
            var user = new EdmEntityType("Tests", "User");
            user.AddKeys(user.AddStructuralProperty("ID", EdmPrimitiveTypeKind.String, false));
            user.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
            user.AddStructuralProperty("Token", EdmPrimitiveTypeKind.Guid);
            var number = new EdmEntityType("Tests", "Number");
            number.AddKeys(number.AddStructuralProperty("ID", EdmPrimitiveTypeKind.Int32, false));
            var container = new EdmEntityContainer("Tests", "Container");
            container.AddEntitySet("Users", user);
            container.AddEntitySet("Numbers", number);
            model.AddElement(user);
            model.AddElement(number);
            model.AddElement(container);
            var users = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["@id"] = "User @id",
                ["other"] = "User other",
                ["@"] = "User @",
                ["@@id"] = "User @@id",
                ["normal"] = "User normal"
            };
            var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = null };

            // Exercise Core's parser rather than ASP.NET OData's separate route-template parser.
            app.Run(async context =>
            {
                try
                {
                    var root = new Uri(context.Request.Scheme + "://" + context.Request.Host + "/odata/");
                    var parser = new ODataUriParser(model, root, new Uri(context.Request.GetEncodedUrl())) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash, Settings = { FilterLimit = FilterLimit } };
                    var parsed = parser.ParseUri();
                    var keySegment = parsed.Path.LastSegment as KeySegment;
                    if (keySegment == null)
                    {
                        throw new ODataException("A key is required.");
                    }

                    if (keySegment.Keys.Single().Value is string key && users.TryGetValue(key, out string? name))
                    {
                        context.Response.ContentType = "application/json";
                        await JsonSerializer.SerializeAsync(context.Response.Body, new { ID = key, Name = name, Uri = parsed.BuildUri(ODataUrlKeyDelimiter.Slash).AbsoluteUri }, jsonOptions, context.RequestAborted);
                    }
                    else
                    {
                        context.Response.StatusCode = StatusCodes.Status404NotFound;
                    }
                }
                catch (ODataException exception)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    context.Response.ContentType = "application/json";
                    await JsonSerializer.SerializeAsync(context.Response.Body, new { Error = exception.Message }, jsonOptions, context.RequestAborted);
                }
            });
        }
    }

    [Theory]
    [InlineData("Users/@id", "@id")]
    [InlineData("Users/%40id", "@id")]
    [InlineData("Users/@id?@id='other'&$select=ID,Name", "@id")]
    [InlineData("Users/@id?@id=null", "@id")]
    [InlineData("Users/@id?@id=''", "@id")]
    [InlineData("Users/@", "@")]
    [InlineData("Users/@@id", "@@id")]
    [InlineData("Users/normal", "normal")]
    [InlineData("Users('@id')", "@id")]
    public async Task KeyLookupReturnsTheLiteralEntity(string path, string expected)
    {
        using var response = await Client.GetAsync("odata/" + path);
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(expected, document.RootElement.GetProperty("ID").GetString());
        Assert.Equal("User " + expected, document.RootElement.GetProperty("Name").GetString());
    }

    [Theory]
    [InlineData("Name eq 'User @id'", 7, HttpStatusCode.OK)]
    [InlineData("Name eq 'User @id'", 8, HttpStatusCode.BadRequest)]
    [InlineData("Name eq 'User @id'", 64, HttpStatusCode.BadRequest)]
    [InlineData("Token in ({1eab3456-1234-4abc-abcd-00000f000000})", 6, HttpStatusCode.OK)]
    [InlineData("Token in ({1eab3456-1234-4abc-abcd-00000f000000})", 7, HttpStatusCode.BadRequest)]
    [InlineData("Token in ({1eab3456-1234-4abc-abcd-00000f000000})", 64, HttpStatusCode.BadRequest)]
    public async Task HttpRequestRespectsConfiguredFilterDepthLimit(string expression, int depth, HttpStatusCode expectedStatus)
    {
        string filter = new string('(', depth) + expression + new string(')', depth);
        string path = "odata/Users/@id?$filter=" + Uri.EscapeDataString(filter) + "&$select=ID";

        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var response = await Client.GetAsync(path);
            Assert.Equal(expectedStatus, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (expectedStatus == HttpStatusCode.BadRequest)
            {
                Assert.Equal(SRResources.UriQueryExpressionParser_TooDeep, document.RootElement.GetProperty("Error").GetString());
            }
            else
            {
                Assert.Equal("@id", document.RootElement.GetProperty("ID").GetString());
            }
        }

        using var validResponse = await Client.GetAsync("odata/Users/@id?$filter=" + Uri.EscapeDataString(expression) + "&$select=ID");
        Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode);
        using var validDocument = JsonDocument.Parse(await validResponse.Content.ReadAsStringAsync());
        Assert.Equal("@id", validDocument.RootElement.GetProperty("ID").GetString());
    }

    [Theory]
    [InlineData("Users/@missing?@missing='other'", HttpStatusCode.NotFound)]
    [InlineData("Numbers/@id?@id=1", HttpStatusCode.BadRequest)]
    [InlineData("Users/@id?$select=Unknown", HttpStatusCode.BadRequest)]
    [InlineData("Users/@id?$filter=Token in ({1e-not-a-guid})", HttpStatusCode.BadRequest)]
    [InlineData("Users/@id?$filter=Token in ({1eab3456-1234-4abc-abcd-00000f000000},'not-a-guid')", HttpStatusCode.BadRequest)]
    public async Task FailedRequestDoesNotAffectTheNextKeyLookup(string path, HttpStatusCode expectedStatus)
    {
        using var failedResponse = await Client.GetAsync("odata/" + path);
        Assert.Equal(expectedStatus, failedResponse.StatusCode);
        if (expectedStatus == HttpStatusCode.BadRequest)
        {
            using var error = JsonDocument.Parse(await failedResponse.Content.ReadAsStringAsync());
            Assert.False(string.IsNullOrEmpty(error.RootElement.GetProperty("Error").GetString()));
        }

        using var response = await Client.GetAsync("odata/Users/@id?@id='other'");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("@id", document.RootElement.GetProperty("ID").GetString());
        Assert.Equal("User @id", document.RootElement.GetProperty("Name").GetString());
    }

    [Theory]
    [InlineData("({1eab3456-1234-4abc-abcd-00000f000000})")]
    [InlineData("({1eab3456-1234-4abc-abcd-00000f000000},{c2081e58-21a5-4a15-b0bd-fff03ebadd30})")]
    public async Task HttpRequestPreservesBracedGuidFiltersAcrossUriRoundTrip(string values)
    {
        string query = "$filter=" + Uri.EscapeDataString("Token in " + values) + "&$select=ID&$orderby=ID&$top=1&$count=true";
        using var response = await Client.GetAsync("odata/Users/@id?" + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("@id", document.RootElement.GetProperty("ID").GetString());
        string rebuilt = document.RootElement.GetProperty("Uri").GetString()!;
        Assert.Contains("Token in " + values, Uri.UnescapeDataString(rebuilt), StringComparison.Ordinal);
        Assert.Contains("$select=ID", rebuilt, StringComparison.Ordinal);
        Assert.Contains("$orderby=ID", rebuilt, StringComparison.Ordinal);
        Assert.Contains("$top=1", rebuilt, StringComparison.Ordinal);
        Assert.Contains("$count=true", rebuilt, StringComparison.Ordinal);

        using var nextResponse = await Client.GetAsync(rebuilt);
        Assert.Equal(HttpStatusCode.OK, nextResponse.StatusCode);
        using var nextDocument = JsonDocument.Parse(await nextResponse.Content.ReadAsStringAsync());
        Assert.Equal(rebuilt, nextDocument.RootElement.GetProperty("Uri").GetString());
    }
}
