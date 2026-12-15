//---------------------------------------------------------------------
// <copyright file="QuotedValueDecodingConsistencyTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData;
using Microsoft.AspNetCore.OData.Batch;
using Microsoft.AspNetCore.OData.Formatter;
using Microsoft.AspNetCore.OData.Query;
using Microsoft.AspNetCore.OData.Routing.Controllers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.E2E.TestCommon.Common;
using Microsoft.OData.Edm;
using Microsoft.OData.ModelBuilder;
using Microsoft.OData.UriParser;
using Microsoft.OData.UriParser.Aggregation;

namespace Microsoft.OData.Core.E2E.Tests.QueryOptionTests;

public class QuotedValueDecodingConsistencyTests : EndToEndTestBase<QuotedValueDecodingConsistencyTests.TestsStartup>
{
    public QuotedValueDecodingConsistencyTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
    }

    [Theory]
    [InlineData("filter")]
    [InlineData("key")]
    public async Task GeneratedBatchOperationQueriesReachPublicParsers(string kind)
    {
        var baseUri = new Uri("http://example.test/odata/");
        string value = "North" + new string('\'', 32) + "Bay";
        string literal = "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
        string path = kind == "filter" ? "Rows?$filter=Label eq " + literal : "Labels(" + literal + ")";
        string payload = JsonSerializer.Serialize(new { requests = new[] { new { id = "query", method = "GET", url = path, headers = new { } } } });
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(payload));
        var message = new TestStreamRequestMessage(stream, new Uri(baseUri, "$batch"), "POST");
        message.SetHeader("Content-Type", "application/json");
        using var messageReader = new ODataMessageReader(message, new ODataMessageReaderSettings { BaseUri = baseUri });
        ODataBatchReader batchReader = await messageReader.CreateODataBatchReaderAsync();
        while (await batchReader.ReadAsync() && batchReader.State != ODataBatchReaderState.Operation)
        {
        }

        Assert.Equal(ODataBatchReaderState.Operation, batchReader.State);
        ODataBatchOperationRequestMessage operation = await batchReader.CreateOperationRequestMessageAsync();
        var parser = new ODataUriParser(TestsStartup.Model, baseUri, operation.Url);
        switch (kind)
        {
            case "filter":
                Assert.Equal(value, Assert.IsType<ConstantNode>(Assert.IsType<BinaryOperatorNode>(parser.ParseFilter().Expression).Right).Value);
                break;
            default:
                Assert.Equal(value, Assert.IsType<KeySegment>(parser.ParsePath().LastSegment).Keys.Single().Value);
                break;
        }
    }

    [Theory]
    [InlineData("$filter=Label eq 'North''Bay'", "Id", 1)]
    [InlineData("$filter=Label eq ''", "Id", 2)]
    [InlineData("$filter=Label eq 'North%27%27Bay' and Amount gt 2&$orderby=Id desc&$select=Id", "Id", 1)]
    public async Task QueryOptionsRemainConsistentInRequestsAndBatch(string query, string property, int expected)
    {
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Microsoft.OData.Core.dll"), typeof(ODataMessageReader).Assembly.Location);
        Assert.Same(typeof(ODataMessageReader).Assembly, Assembly.Load(typeof(DefaultODataBatchHandler).Assembly.GetReferencedAssemblies().Single(assembly => assembly.Name == "Microsoft.OData.Core")));
        using HttpResponseMessage direct = await Client.GetAsync("odata/Rows?" + query);
        string directBody = await direct.Content.ReadAsStringAsync();
        Assert.True(direct.IsSuccessStatusCode, directBody);
        using JsonDocument directJson = JsonDocument.Parse(directBody);
        JsonElement directValues = directJson.RootElement.ValueKind == JsonValueKind.Array ? directJson.RootElement : directJson.RootElement.GetProperty("value");
        Assert.Equal(expected, directValues[0].GetProperty(property).GetInt32());
        string payload = JsonSerializer.Serialize(new { requests = new[] { new { id = "query", method = "GET", url = "Rows?" + query, headers = new Dictionary<string, string>() } } });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using HttpResponseMessage batch = await Client.PostAsync("odata/$batch", content);
        string batchBody = await batch.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        using JsonDocument batchJson = JsonDocument.Parse(batchBody);
        JsonElement operation = Assert.Single(batchJson.RootElement.GetProperty("responses").EnumerateArray());
        Assert.Equal(200, operation.GetProperty("status").GetInt32());
        JsonElement operationBody = operation.GetProperty("body");
        JsonElement batchValues = operationBody.ValueKind == JsonValueKind.Array ? operationBody : operationBody.GetProperty("value");
        Assert.Equal(expected, batchValues[0].GetProperty(property).GetInt32());
        Assert.Equal(directValues.GetRawText(), batchValues.GetRawText());
    }

    [Theory]
    [InlineData("North''Bay", "North'Bay")]
    [InlineData("North%27%27Bay", "North'Bay")]
    [InlineData("", "")]
    [InlineData("%27%27", "'")]
    [InlineData("North%2527%2527Bay", "North%27%27Bay")]
    public async Task QuotedValuesRoundTripThroughQueryRequests(string literal, string expected)
    {
        using HttpResponseMessage response = await Client.GetAsync("odata/Labels('" + literal + "')");
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal(expected, json.RootElement.GetProperty("Key").GetString());
        string payload = JsonSerializer.Serialize(new { requests = new[] { new { id = "key", method = "GET", url = "Labels('" + expected.Replace("'", "''", StringComparison.Ordinal) + "')", headers = new { } } } });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using HttpResponseMessage batch = await Client.PostAsync("odata/$batch", content);
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        using JsonDocument batchJson = JsonDocument.Parse(await batch.Content.ReadAsStringAsync());
        JsonElement operation = Assert.Single(batchJson.RootElement.GetProperty("responses").EnumerateArray());
        Assert.Equal(200, operation.GetProperty("status").GetInt32());
        Assert.Equal(expected, operation.GetProperty("body").GetProperty("Key").GetString());
        var parser = new ODataUriParser(TestsStartup.Model, new Uri("http://example.test/odata/"), new Uri("http://example.test/odata/Labels('" + literal + "')"));
        Assert.Equal(expected, Assert.IsType<KeySegment>(parser.ParsePath().LastSegment).Keys.Single().Value);
    }

    [Fact]
    public async Task EncodedUnicodeKeyRetainsDecodedText()
    {
        string path = "Labels('%C3%A9%F0%9F%98%80%27%27%E6%B5%B7')";
        string expected = "\u00e9\U0001f600'\u6d77";
        using HttpResponseMessage response = await Client.GetAsync("odata/" + path);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal(expected, json.RootElement.GetProperty("Key").GetString());
        var root = new Uri("http://example.test/odata/");
        var parser = new ODataUriParser(TestsStartup.Model, root, new Uri(root, path));
        Assert.Equal(expected, Assert.IsType<KeySegment>(parser.ParsePath().LastSegment).Keys.Single().Value);
    }

    [Theory]
    [InlineData("North''Bay", "North'Bay")]
    [InlineData("North%27%27Bay", "North'Bay")]
    [InlineData("", "")]
    [InlineData("%27%27", "'")]
    [InlineData("%C3%A9%F0%9F%98%80%27%27%E6%B5%B7", "\u00e9\U0001f600'\u6d77")]
    [InlineData("North%2527%2527Bay", "North%27%27Bay")]
    public async Task QuotedNavigationBindingsRetainKeys(string literal, string expected)
    {
        string payload = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["Id"] = 3,
            ["PrimaryLabel@odata.bind"] = "http://localhost/odata/Labels('" + literal + "')",
            ["RelatedLabels@odata.bind"] = new[] { "http://localhost/odata/Labels('" + literal + "')" }
        });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await Client.PostAsync("odata/Rows", content);
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using JsonDocument json = JsonDocument.Parse(body);
        Assert.Equal(expected, json.RootElement.GetProperty("singleton").GetString());
        Assert.Equal(expected, Assert.Single(json.RootElement.GetProperty("collection").EnumerateArray()).GetString());
    }

    [Theory]
    [InlineData("PrimaryLabel@odata.bind", false)]
    [InlineData("RelatedLabels@odata.bind", true)]
    public async Task MalformedNavigationBindingRetainsParserValidation(string navigation, bool collection)
    {
        string link = "http://localhost/odata/Labels('North'Bay')";
        object binding = collection ? new[] { link } : link;
        string payload = JsonSerializer.Serialize(new Dictionary<string, object> { ["Id"] = 3, [navigation] = binding });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await Client.PostAsync("odata/Rows", content);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var parser = new ODataUriParser(TestsStartup.Model, new Uri("http://localhost/odata/"), new Uri(link));
        Assert.Throws<ODataException>(() => parser.ParsePath());
        using HttpResponseMessage next = await Client.GetAsync("odata/Rows?$select=Id");
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
    }

    [Theory]
    [InlineData("Rows?$filter=Label eq 'North'Bay'", HttpStatusCode.BadRequest)]
    [InlineData("Labels('North'Bay')", HttpStatusCode.NotFound)]
    public async Task InvalidQueryRetainsFailureAndNextRequestSucceeds(string path, HttpStatusCode expected)
    {
        using HttpResponseMessage invalid = await Client.GetAsync("odata/" + path);
        Assert.Equal(expected, invalid.StatusCode);
        using HttpResponseMessage valid = await Client.GetAsync("odata/Rows?$select=Id");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    public class TestsStartup : TestStartupBase
    {
        public static readonly IEdmModel Model;

        static TestsStartup()
        {
            var builder = new ODataConventionModelBuilder { Namespace = "Consistency" };
            builder.EntitySet<Row>("Rows");
            builder.EntitySet<LabelEntity>("Labels");
            Model = builder.GetEdmModel();
        }

        public override void ConfigureServices(IServiceCollection services)
        {
            services.ConfigureControllers(typeof(ConsistencyController), typeof(MetadataController));
            services.AddControllers().AddOData(options => options.EnableQueryFeatures().AddRouteComponents("odata", Model, new DefaultODataBatchHandler()));
        }
    }

    public class Row
    {
        public int Id { get; set; }
        public string Label { get; set; } = "";
        public int Amount { get; set; }
        public Place Place { get; set; } = new Place();
        public List<Row> Children { get; set; } = new List<Row>();
        public Row? Owner { get; set; }
        public LabelEntity? PrimaryLabel { get; set; }
        public List<LabelEntity> RelatedLabels { get; set; } = new List<LabelEntity>();
    }

    public class Place
    {
        public string City { get; set; } = "";
    }

    public class LabelEntity
    {
        [Key]
        public string Key { get; set; } = "";
    }

    public class ConsistencyController : ODataController
    {
        [EnableQuery]
        [HttpGet("odata/Rows")]
        public IActionResult GetRows()
        {
            return Ok(new[]
            {
                new Row { Id = 1, Label = "North'Bay", Amount = 3, Place = new Place { City = "Bay" }, Children = new List<Row> { new Row { Id = 11, Label = "Child", Owner = new Row { Id = 21 } } } },
                new Row { Id = 2, Label = "", Amount = 4, Place = new Place { City = "Bay" } }
            }.AsQueryable());
        }

        [EnableQuery]
        [HttpGet("odata/Labels({key})")]
        public IActionResult GetLabel([FromODataUri] string key)
        {
            return Ok(new LabelEntity { Key = key ?? "" });
        }

        [HttpPost("odata/Rows")]
        public IActionResult PostRow([FromBody] Row row)
        {
            return Ok(new { singleton = row.PrimaryLabel?.Key, collection = row.RelatedLabels.Select(label => label.Key).ToArray() });
        }
    }
}
