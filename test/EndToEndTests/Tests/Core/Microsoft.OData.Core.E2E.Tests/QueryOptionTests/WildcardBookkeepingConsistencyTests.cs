//---------------------------------------------------------------------
// <copyright file="WildcardBookkeepingConsistencyTests.cs" company="Microsoft">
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

public class WildcardBookkeepingConsistencyTests : EndToEndTestBase<WildcardBookkeepingConsistencyTests.TestsStartup>
{
    public WildcardBookkeepingConsistencyTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task GeneratedBatchOperationQueriesReachPublicParsers()
    {
        var baseUri = new Uri("http://example.test/odata/");
        string path = "Rows?$select=Label," + string.Join(",", Enumerable.Repeat("*", 32));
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
        WildcardSelectItem[] wildcards = parser.ParseSelectAndExpand().SelectedItems.Cast<WildcardSelectItem>().ToArray();
        Assert.Equal(32, wildcards.Length);
        Assert.Single(wildcards[0].SubsumedSelectItems);
        Assert.All(wildcards.Skip(1), wildcard => Assert.Empty(wildcard.SubsumedSelectItems));
    }

    [Theory]
    [InlineData("$select=Label,*,Amount,*,Children,*", "Id", 1)]
    [InlineData("$select=Label,*,Amount,*&$expand=Children($select=Id,*,Label,*)", "Id", 1)]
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
        if (query.Contains("$expand=Children", StringComparison.Ordinal))
        {
            JsonElement child = Assert.Single(directValues[0].GetProperty("Children").EnumerateArray());
            Assert.Equal(11, child.GetProperty("Id").GetInt32());
            Assert.Equal("Child", child.GetProperty("Label").GetString());
            Assert.Equal(0, child.GetProperty("Amount").GetInt32());
            Assert.False(child.TryGetProperty("Owner", out _));
        }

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
        var selectParser = new ODataUriParser(model, root, new Uri(root, "Rows?$select=Label,*,Amount,*,Children,*"));
        SelectExpandClause clause = selectParser.ParseSelectAndExpand();
        WildcardSelectItem[] wildcards = clause.SelectedItems.OfType<WildcardSelectItem>().ToArray();
        Assert.Equal(3, wildcards.Length);
        Assert.Equal(3, wildcards[0].SubsumedSelectItems.Count());
        Assert.Empty(wildcards[1].SubsumedSelectItems);
        Assert.Empty(wildcards[2].SubsumedSelectItems);
    }

    [Fact]
    public async Task WildcardDoesNotHideInvalidPathsOrAffectTheNextRequest()
    {
        using HttpResponseMessage invalid = await Client.GetAsync("odata/Rows?$select=*,Missing");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using HttpResponseMessage valid = await Client.GetAsync("odata/Rows?$select=Id");
        string body = await valid.Content.ReadAsStringAsync();
        Assert.True(valid.IsSuccessStatusCode, body);
        using JsonDocument json = JsonDocument.Parse(body);
        JsonElement values = json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement : json.RootElement.GetProperty("value");
        Assert.Equal(2, values.GetArrayLength());
        Assert.Equal(1, values[0].GetProperty("Id").GetInt32());
        Assert.False(values[0].TryGetProperty("Amount", out _));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(16)]
    public void NestedWildcardsRetainIndependentOwnershipAtConfiguredDepth(int depth)
    {
        string expansion = "Children($select=Id,*,Label,*)";
        for (int level = 1; level < depth; level++)
        {
            expansion = "Children($select=Id,*,Label,*;$expand=" + expansion + ")";
        }

        var root = new Uri("http://example.test/odata/");
        var request = new Uri(root, "Rows?$select=Id,*,Label,*&$expand=" + expansion);
        var parser = new ODataUriParser(TestsStartup.Model, root, request);
        parser.Settings.MaximumExpansionDepth = depth;
        SelectExpandClause clause = parser.ParseSelectAndExpand();
        var owners = new HashSet<WildcardSelectItem>();
        for (int level = 0; level <= depth; level++)
        {
            WildcardSelectItem[] wildcards = clause.SelectedItems.OfType<WildcardSelectItem>().ToArray();
            Assert.Equal(level == 0 || level == depth ? 2 : 1, wildcards.Length);
            Assert.True(owners.Add(wildcards[0]));
            Assert.Equal(new[] { "Id", "Label" }, wildcards[0].SubsumedSelectItems.Cast<PathSelectItem>().Select(item => item.SelectedPath.LastSegment.Identifier));
            Assert.All(wildcards.Skip(1), wildcard => Assert.Empty(wildcard.SubsumedSelectItems));
            if (level == depth)
            {
                Assert.Empty(clause.SelectedItems.OfType<ExpandedNavigationSelectItem>());
            }
            else
            {
                clause = Assert.Single(clause.SelectedItems.OfType<ExpandedNavigationSelectItem>()).SelectAndExpand;
            }
        }

        var beyond = new ODataUriParser(TestsStartup.Model, root, request);
        beyond.Settings.MaximumExpansionDepth = depth - 1;
        Assert.Throws<ODataException>(() => beyond.ParseSelectAndExpand());
    }

    [Theory]
    [InlineData("$select=Label,,*")]
    [InlineData("$select=Label($apply=aggregate(Amount with sum as Total)),*")]
    [InlineData("$select=Label,*,Missing")]
    public async Task InvalidWildcardRequestDoesNotAffectIndependentBatchOperations(string query)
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
