//---------------------------------------------------------------------
// <copyright file="ExpandNormalizationConsistencyTests.cs" company="Microsoft">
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

public class ExpandNormalizationConsistencyTests : EndToEndTestBase<ExpandNormalizationConsistencyTests.TestsStartup>
{
    public ExpandNormalizationConsistencyTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
    }

    [Fact]
    public async Task GeneratedBatchOperationQueriesReachPublicParsers()
    {
        var baseUri = new Uri("http://example.test/odata/");
        string path = "Rows?$expand=" + string.Join(",", Enumerable.Range(0, 32).Select(i => "Children($expand=Missing" + i + ")"));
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
        ODataException error = Assert.Throws<ODataException>(() => parser.ParseSelectAndExpand());
        Assert.Contains("Missing31", error.Message);
    }

    [Theory]
    [InlineData("$expand=Children($expand=Owner),Children($select=Id),Children", "Id", 1, true, true)]
    [InlineData("$expand=Children($filter=Id eq 99;$select=Id),Children($select=Label;$expand=Owner($select=Id))&$select=Id", "Id", 1, true, true)]
    [InlineData("$expand=Children($select=Label;$expand=Owner($select=Id)),Children($filter=Id eq 99;$select=Id)&$select=Id", "Id", 1, false, false)]
    [InlineData("$expand=Children&$select=Id", "Id", 1, true, false)]
    [InlineData("$expand=Children($filter=Id eq 11)&$select=Id", "Id", 1, true, false)]
    [InlineData("$expand=Children($filter=Id eq 99)&$select=Id", "Id", 1, false, false)]
    public async Task QueryOptionsRemainConsistentInRequestsAndBatch(string query, string property, int expected, bool hasChildren, bool hasOwner)
    {
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Microsoft.OData.Core.dll"), typeof(ODataMessageReader).Assembly.Location);
        Assert.Same(typeof(ODataMessageReader).Assembly, Assembly.Load(typeof(DefaultODataBatchHandler).Assembly.GetReferencedAssemblies().Single(assembly => assembly.Name == "Microsoft.OData.Core")));
        using HttpResponseMessage direct = await Client.GetAsync("odata/Rows?" + query);
        string directBody = await direct.Content.ReadAsStringAsync();
        Assert.True(direct.IsSuccessStatusCode, directBody);
        using JsonDocument directJson = JsonDocument.Parse(directBody);
        JsonElement directValues = directJson.RootElement.ValueKind == JsonValueKind.Array ? directJson.RootElement : directJson.RootElement.GetProperty("value");
        Assert.Equal(expected, directValues[0].GetProperty(property).GetInt32());
        if (hasChildren)
        {
            JsonElement child = Assert.Single(directValues[0].GetProperty("Children").EnumerateArray());
            Assert.Equal(11, child.GetProperty("Id").GetInt32());
            if (hasOwner)
            {
                Assert.Equal(21, child.GetProperty("Owner").GetProperty("Id").GetInt32());
            }
            else
            {
                Assert.False(child.TryGetProperty("Owner", out _));
                Assert.Equal("Child", child.GetProperty("Label").GetString());
                Assert.Equal(0, child.GetProperty("Amount").GetInt32());
                Assert.Equal("", child.GetProperty("Place").GetProperty("City").GetString());
                Assert.False(directValues[0].TryGetProperty("Amount", out _));
            }

            if (hasOwner && query.EndsWith("&$select=Id", StringComparison.Ordinal))
            {
                Assert.Equal("Child", child.GetProperty("Label").GetString());
                Assert.False(child.TryGetProperty("Amount", out _));
                Assert.False(directValues[0].TryGetProperty("Amount", out _));
            }
        }
        else
        {
            Assert.Empty(directValues[0].GetProperty("Children").EnumerateArray());
            Assert.False(directValues[0].TryGetProperty("Amount", out _));
        }

        Assert.Empty(directValues[1].GetProperty("Children").EnumerateArray());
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
        var selectParser = new ODataUriParser(model, root, new Uri(root, "Rows?$expand=Children($top=1;$expand=Owner),Children($top=2;$expand=Owner($select=Id)),Children"));
        SelectExpandClause clause = selectParser.ParseSelectAndExpand();
        var expanded = Assert.Single(clause.SelectedItems.OfType<ExpandedNavigationSelectItem>());
        Assert.Null(expanded.TopOption);
        Assert.Single(expanded.SelectAndExpand.SelectedItems.OfType<ExpandedNavigationSelectItem>());
    }

    [Fact]
    public void DuplicateExpandsRetainConfiguredDepthValidation()
    {
        var root = new Uri("http://example.test/odata/");
        var request = new Uri(root, "Rows?$expand=Children($expand=Owner),Children");
        var configured = new ODataUriParser(TestsStartup.Model, root, request);
        configured.Settings.MaximumExpansionDepth = 1;
        Assert.Throws<ODataException>(() => configured.ParseSelectAndExpand());
        var defaults = new ODataUriParser(TestsStartup.Model, root, request);
        Assert.Single(defaults.ParseSelectAndExpand().SelectedItems.OfType<ExpandedNavigationSelectItem>());
    }

    [Theory]
    [InlineData("Rows?$expand=Missing", HttpStatusCode.BadRequest)]
    [InlineData("Rows?$expand=Children($filter=Missing eq 1)", HttpStatusCode.BadRequest)]
    [InlineData("Rows?$expand=Children($expand=Missing),Children", HttpStatusCode.BadRequest)]
    public async Task InvalidQueryRetainsFailureAndNextRequestSucceeds(string path, HttpStatusCode expected)
    {
        using HttpResponseMessage invalid = await Client.GetAsync("odata/" + path);
        Assert.Equal(expected, invalid.StatusCode);
        using HttpResponseMessage valid = await Client.GetAsync("odata/Rows?$select=Id");
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void DuplicateExpandsRetainConfiguredCountBoundary(int maximum, bool accepted)
    {
        var root = new Uri("http://example.test/odata/");
        var request = new Uri(root, "Rows?$expand=Children($select=Id),Children($select=Label),Owner($select=Id)");
        var parser = new ODataUriParser(TestsStartup.Model, root, request);
        parser.Settings.MaximumExpansionCount = maximum;
        if (accepted)
        {
            SelectExpandClause clause = parser.ParseSelectAndExpand();
            var expansions = clause.SelectedItems.OfType<ExpandedNavigationSelectItem>().ToArray();
            Assert.Equal(2, expansions.Length);
            var children = Assert.Single(expansions, item => item.PathToNavigationProperty.LastSegment.Identifier == "Children");
            Assert.Equal(new[] { "Label", "Id" }, children.SelectAndExpand.SelectedItems.Cast<PathSelectItem>().Select(item => item.SelectedPath.LastSegment.Identifier));
        }
        else
        {
            Assert.Throws<ODataException>(() => parser.ParseSelectAndExpand());
            Assert.Throws<ODataException>(() => parser.ParseSelectAndExpand());
        }

        var defaults = new ODataUriParser(TestsStartup.Model, root, request);
        Assert.Equal(2, defaults.ParseSelectAndExpand().SelectedItems.OfType<ExpandedNavigationSelectItem>().Count());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(16)]
    public void NestedDuplicateExpandsRetainConfiguredDepthBoundary(int depth)
    {
        string expansion = "Children($select=Id)";
        for (int level = 1; level < depth; level++)
        {
            expansion = "Children($expand=" + expansion + "),Children($select=Id)";
        }

        var root = new Uri("http://example.test/odata/");
        var request = new Uri(root, "Rows?$expand=" + expansion);
        var parser = new ODataUriParser(TestsStartup.Model, root, request);
        parser.Settings.MaximumExpansionDepth = depth;
        SelectExpandClause clause = parser.ParseSelectAndExpand();
        for (int level = 0; level < depth; level++)
        {
            var child = Assert.Single(clause.SelectedItems.OfType<ExpandedNavigationSelectItem>());
            Assert.Equal("Children", child.PathToNavigationProperty.LastSegment.Identifier);
            clause = child.SelectAndExpand;
            Assert.Equal("Id", Assert.IsType<PathSelectItem>(Assert.Single(clause.SelectedItems.OfType<PathSelectItem>())).SelectedPath.LastSegment.Identifier);
        }

        Assert.Empty(clause.SelectedItems.OfType<ExpandedNavigationSelectItem>());
        var beyond = new ODataUriParser(TestsStartup.Model, root, request);
        beyond.Settings.MaximumExpansionDepth = depth - 1;
        Assert.Throws<ODataException>(() => beyond.ParseSelectAndExpand());
        var next = new ODataUriParser(TestsStartup.Model, root, new Uri(root, "Rows?$expand=Children"));
        Assert.Single(next.ParseSelectAndExpand().SelectedItems.OfType<ExpandedNavigationSelectItem>());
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
