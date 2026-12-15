//---------------------------------------------------------------------
// <copyright file="GroupByLookupConsistencyTests.cs" company="Microsoft">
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

public class GroupByLookupConsistencyTests : EndToEndTestBase<GroupByLookupConsistencyTests.TestsStartup>
{
    public GroupByLookupConsistencyTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task GeneratedBatchOperationQueriesReachPublicParsers()
    {
        var baseUri = new Uri("http://example.test/odata/");
        string path = "Rows?$apply=groupby((" + string.Join(",", Enumerable.Repeat("Place/City", 32)) + "))";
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
        var group = Assert.IsType<GroupByTransformationNode>(Assert.Single(parser.ParseApply().Transformations));
        Assert.Equal(32, Assert.Single(group.GroupingProperties).ChildTransformations.Count);
    }

    [Theory]
    [InlineData("$apply=groupby((Place/City),aggregate(Amount with sum as Total))", "Total", 7)]
    [InlineData("$apply=filter(Amount gt 3)/groupby((Place/City),aggregate(Amount with sum as Total))&$filter=Total gt 3&$orderby=Total desc&$top=1", "Total", 4)]
    public async Task QueryOptionsRemainConsistentInRequestsAndBatch(string query, string property, int expected)
    {
        Assembly coreAssembly = typeof(ODataMessageReader).Assembly;
        Assert.Equal("Microsoft.OData.Core", coreAssembly.GetName().Name);
        Assert.Same(coreAssembly, Assembly.Load(typeof(DefaultODataBatchHandler).Assembly.GetReferencedAssemblies().Single(assembly => assembly.Name == "Microsoft.OData.Core")));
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

    [Fact]
    public void PublicQueryTreeRetainsExistingBehavior()
    {
        IEdmModel model = TestsStartup.Model;
        var root = new Uri("http://example.test/odata/");
        var groupParser = new ODataUriParser(model, root, new Uri(root, "Rows?$apply=groupby((Place,Place/City,Place,Place/City))"));
        var group = Assert.IsType<GroupByTransformationNode>(Assert.Single(groupParser.ParseApply().Transformations));
        GroupByPropertyNode[] properties = group.GroupingProperties.ToArray();
        Assert.Equal(2, properties.Length);
        Assert.NotNull(properties[0].Expression);
        Assert.Equal(new[] { "City", "City" }, properties[0].ChildTransformations.Select(property => property.Name));
        Assert.Empty(properties[1].ChildTransformations);
    }

    [Theory]
    [InlineData("Rows?$apply=groupby((Place/Missing))", HttpStatusCode.BadRequest)]
    public async Task InvalidQueryRetainsFailureAndNextRequestSucceeds(string path, HttpStatusCode expected)
    {
        using HttpResponseMessage invalid = await Client.GetAsync("odata/" + path);
        Assert.Equal(expected, invalid.StatusCode);
        using HttpResponseMessage valid = await Client.GetAsync("odata/Rows?$select=Id");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Theory]
    [InlineData("$apply=groupby((Place/City,Missing))")]
    [InlineData("$apply=groupby((Place/City)")]
    [InlineData("$apply=groupby((Children))")]
    public async Task InvalidGroupByDoesNotAffectIndependentBatchOperations(string query)
    {
        using HttpResponseMessage invalid = await Client.GetAsync("odata/Rows?" + query);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        string payload = JsonSerializer.Serialize(new
        {
            requests = new[]
            {
                new { id = "invalid", method = "GET", url = "Rows?" + query, headers = new Dictionary<string, string>() },
                new { id = "valid", method = "GET", url = "Rows?$select=Id", headers = new Dictionary<string, string>() }
            }
        });
        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using HttpResponseMessage batch = await Client.PostAsync("odata/$batch", content);
        string body = await batch.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, batch.StatusCode);
        using JsonDocument json = JsonDocument.Parse(body);
        var operations = json.RootElement.GetProperty("responses").EnumerateArray().ToDictionary(operation => operation.GetProperty("id").GetString()!);
        Assert.Equal(2, operations.Count);
        Assert.Equal(400, operations["invalid"].GetProperty("status").GetInt32());
        Assert.Equal(200, operations["valid"].GetProperty("status").GetInt32());
        JsonElement operationBody = operations["valid"].GetProperty("body");
        JsonElement values = operationBody.ValueKind == JsonValueKind.Array ? operationBody : operationBody.GetProperty("value");
        Assert.Equal(2, values.GetArrayLength());
        Assert.Equal(1, values[0].GetProperty("Id").GetInt32());
        Assert.Equal(new[] { "Id" }, values[0].EnumerateObject().Select(property => property.Name));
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
