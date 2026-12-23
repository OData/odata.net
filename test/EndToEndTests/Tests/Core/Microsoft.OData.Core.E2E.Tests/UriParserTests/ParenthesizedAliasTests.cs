//---------------------------------------------------------------------
// <copyright file="ParenthesizedAliasTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Formatter;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Results;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.E2E.TestCommon.Common;
using Microsoft.OData.ModelBuilder;

namespace Microsoft.OData.Core.E2E.Tests.UriParserTests;

public class ParenthesizedAliasTests : EndToEndTestBase<ParenthesizedAliasTests.TestsStartup>
{
    public ParenthesizedAliasTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
        Factory.Server.AllowSynchronousIO = false;
    }

    public class TestsStartup : TestStartupBase
    {
        public override void ConfigureServices(IServiceCollection services)
        {
            var builder = new ODataConventionModelBuilder();
            builder.EntitySet<AliasUser>("Users").EntityType.HasKey(user => user.ID);
            builder.EntitySet<AliasNumber>("Numbers").EntityType.HasKey(number => number.ID);
            services.ConfigureControllers(typeof(UsersController), typeof(NumbersController));
            services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("odata", builder.GetEdmModel()));
        }
    }

    public class AliasUser
    {
        public string ID { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public class AliasNumber
    {
        public int ID { get; set; }
        public string Name { get; set; } = "";
    }

    public class UsersController : ODataController
    {
        [EnableQuery]
        public SingleResult<AliasUser> Get([FromODataUri] string key)
        {
            return SingleResult.Create(new[]
            {
                new AliasUser { ID = "@id", Name = "User @id" },
                new AliasUser { ID = "other", Name = "User other" }
            }.AsQueryable().Where(user => user.ID == key));
        }
    }

    public class NumbersController : ODataController
    {
        [EnableQuery]
        public SingleResult<AliasNumber> Get([FromODataUri] int key)
        {
            return SingleResult.Create(new[]
            {
                new AliasNumber { ID = 1, Name = "Number one" },
                new AliasNumber { ID = 2, Name = "Number two" }
            }.AsQueryable().Where(number => number.ID == key));
        }
    }

    [Theory]
    [InlineData("@id", false)]
    [InlineData("@id", true)]
    [InlineData("other", false)]
    [InlineData("other", true)]
    public async Task HttpRequestResolvesStringKeyAliasWithoutAFilter(string expected, bool select)
    {
        string options = select ? "&$select=ID" : "";
        using var response = await Client.GetAsync("odata/Users(@id)?@id='" + expected + "'" + options);
        string body = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(expected, document.RootElement.GetProperty("ID").GetString());
        Assert.Equal(!select, document.RootElement.TryGetProperty("Name", out var name));
        if (!select)
        {
            Assert.Equal("User " + expected, name.GetString());
        }

        string next = expected == "@id" ? "other" : "@id";
        using var nextResponse = await Client.GetAsync("odata/Users(@id)?@id='" + next + "'" + options);
        Assert.Equal(HttpStatusCode.OK, nextResponse.StatusCode);
        using var nextDocument = JsonDocument.Parse(await nextResponse.Content.ReadAsStringAsync());
        Assert.Equal(next, nextDocument.RootElement.GetProperty("ID").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HttpRequestResolvesNumericKeyAliasWithoutAFilter(bool select)
    {
        string options = select ? "&$select=ID" : "";
        using var response = await Client.GetAsync("odata/Numbers(@id)?@id=1" + options);
        string body = await response.Content.ReadAsStringAsync();

        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(1, document.RootElement.GetProperty("ID").GetInt32());
        Assert.Equal(!select, document.RootElement.TryGetProperty("Name", out var name));
        if (!select)
        {
            Assert.Equal("Number one", name.GetString());
        }

        using var nextResponse = await Client.GetAsync("odata/Numbers(@id)?@id=2" + options);
        Assert.Equal(HttpStatusCode.OK, nextResponse.StatusCode);
        using var nextDocument = JsonDocument.Parse(await nextResponse.Content.ReadAsStringAsync());
        Assert.Equal(2, nextDocument.RootElement.GetProperty("ID").GetInt32());
    }

    [Theory]
    [InlineData("Users(@id)?@id='unterminated")]
    [InlineData("Numbers(@id)?@id='not-a-number'")]
    public async Task InvalidKeyAliasDoesNotAffectTheNextRequest(string path)
    {
        using var response = await Client.GetAsync("odata/" + path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var nextResponse = await Client.GetAsync("odata/Users(@id)?@id='other'");
        Assert.Equal(HttpStatusCode.OK, nextResponse.StatusCode);
        using var document = JsonDocument.Parse(await nextResponse.Content.ReadAsStringAsync());
        Assert.Equal("other", document.RootElement.GetProperty("ID").GetString());
        Assert.Equal("User other", document.RootElement.GetProperty("Name").GetString());
    }
}
