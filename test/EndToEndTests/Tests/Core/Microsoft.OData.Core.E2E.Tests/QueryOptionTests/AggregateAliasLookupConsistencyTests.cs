//---------------------------------------------------------------------
// <copyright file="AggregateAliasLookupConsistencyTests.cs" company="Microsoft">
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

public class AggregateAliasLookupConsistencyTests : EndToEndTestBase<AggregateAliasLookupConsistencyTests.TestsStartup>
{
    public AggregateAliasLookupConsistencyTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task GeneratedBatchOperationQueriesReachPublicParsers()
    {
        var baseUri = new Uri("http://example.test/odata/");
        string path = "Rows?$apply=aggregate(" + string.Join(",", Enumerable.Range(0, 32).Select(i => "Amount with sum as A" + i)) + ")/aggregate(A31 with average as Total)";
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
        var aggregate = Assert.IsType<AggregateTransformationNode>(parser.ParseApply().Transformations.Last());
        Assert.Equal(EdmPrimitiveTypeKind.Double, Assert.IsType<AggregateExpression>(Assert.Single(aggregate.AggregateExpressions)).TypeReference.PrimitiveKind());
    }

    [Theory]
    [InlineData("$apply=aggregate(Amount with sum as First,Amount with max as Last)/aggregate(First with sum as Total,Last with max as Maximum)", "Total", 7)]
    [InlineData("$apply=aggregate(Amount with sum as First,Amount with max as Last)/aggregate(First with sum as Total,Last with max as Maximum)", "Maximum", 4)]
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

    [Fact]
    public async Task FailedAggregateDoesNotAffectIndependentRequests()
    {
        using HttpResponseMessage invalid = await Client.GetAsync("odata/Rows?$apply=aggregate(Amount with sum as Value,Label with max as Text)/aggregate(Value with average as Value,Text with average as Invalid)");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        Task<HttpResponseMessage> integerRequest = Client.GetAsync("odata/Rows?$apply=aggregate(Amount with sum as Value)/aggregate(Value with sum as Total)");
        Task<HttpResponseMessage> doubleRequest = Client.GetAsync("odata/Rows?$apply=aggregate(Amount with average as Value)/aggregate(Value with sum as Total)");
        await Task.WhenAll(integerRequest, doubleRequest);
        using HttpResponseMessage integerResponse = await integerRequest;
        using HttpResponseMessage doubleResponse = await doubleRequest;
        string integerBody = await integerResponse.Content.ReadAsStringAsync();
        string doubleBody = await doubleResponse.Content.ReadAsStringAsync();
        Assert.True(integerResponse.IsSuccessStatusCode, integerBody);
        Assert.True(doubleResponse.IsSuccessStatusCode, doubleBody);
        using JsonDocument integerJson = JsonDocument.Parse(integerBody);
        using JsonDocument doubleJson = JsonDocument.Parse(doubleBody);
        JsonElement integerValues = integerJson.RootElement.ValueKind == JsonValueKind.Array ? integerJson.RootElement : integerJson.RootElement.GetProperty("value");
        JsonElement doubleValues = doubleJson.RootElement.ValueKind == JsonValueKind.Array ? doubleJson.RootElement : doubleJson.RootElement.GetProperty("value");
        Assert.Equal(7, Assert.Single(integerValues.EnumerateArray()).GetProperty("Total").GetInt32());
        Assert.Equal(3.5, Assert.Single(doubleValues.EnumerateArray()).GetProperty("Total").GetDouble());
    }

    [Fact]
    public void PublicQueryTreeRetainsExistingBehavior()
    {
        IEdmModel model = TestsStartup.Model;
        var root = new Uri("http://example.test/odata/");
        var applyParser = new ODataUriParser(model, root, new Uri(root, "Rows?$apply=aggregate(Amount with sum as Value)/aggregate(Value with average as Value)/aggregate(Value with sum as Total)"));
        AggregateTransformationNode[] aggregates = applyParser.ParseApply().Transformations.Cast<AggregateTransformationNode>().ToArray();
        Assert.Equal(EdmPrimitiveTypeKind.Int32, Assert.IsType<AggregateExpression>(Assert.Single(aggregates[0].AggregateExpressions)).TypeReference.PrimitiveKind());
        Assert.Equal(EdmPrimitiveTypeKind.Double, Assert.IsType<AggregateExpression>(Assert.Single(aggregates[2].AggregateExpressions)).TypeReference.PrimitiveKind());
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
