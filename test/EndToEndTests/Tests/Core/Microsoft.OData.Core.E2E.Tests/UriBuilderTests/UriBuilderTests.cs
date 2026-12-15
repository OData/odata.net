//---------------------------------------------------------------------
// <copyright file="UriBuilderTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Microsoft.OData.Core.E2E.Tests.UriBuilderTests;

public class UriBuilderTests
{
    private readonly Uri _baseUri = new Uri("http://localhost/");
    private readonly ODataUriParserSettings _settings = new ODataUriParserSettings();

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(32, false)]
    [InlineData(128, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(32, true)]
    [InlineData(128, true)]
    public void OrderByRequests_PreserveRoundTrip(int count, bool slash)
    {
        var model = new EdmModel();
        var type = new EdmEntityType("RoundTrip", "Node");
        type.AddKeys(type.AddStructuralProperty("ID", EdmPrimitiveTypeKind.Int32, false));
        type.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
        var container = new EdmEntityContainer("RoundTrip", "Container");
        container.AddEntitySet("Nodes", type);
        model.AddElement(type);
        model.AddElement(container);
        var names = Enumerable.Range(0, count).Select(index => index % 2 == 0 ? "Name" : "ID").ToArray();
        string input = string.Join(",", names.Select((name, index) => name + (index % 3 == 0 ? " desc" : " asc")));
        string canonical = string.Join(",", names.Select((name, index) => name + (index % 3 == 0 ? " desc" : "")));
        var request = new Uri(this._baseUri, "Nodes(1)" + (count == 0 ? "" : "?$orderby=" + Uri.EscapeDataString(input)));
        var parsed = new ODataUriParser(model, this._baseUri, request).ParseUri();
        var delimiter = slash ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        Uri actual = parsed.BuildUri(delimiter);

        Assert.Equal(this._baseUri + (slash ? "Nodes/1" : "Nodes(1)") + (count == 0 ? "" : "?$orderby=" + Uri.EscapeDataString(canonical)), actual.OriginalString);
        var reparsed = new ODataUriParser(model, this._baseUri, actual) { UrlKeyDelimiter = delimiter }.ParseUri();
        var clause = reparsed.OrderBy;
        for (int index = 0; index < count; index++)
        {
            Assert.NotNull(clause);
            Assert.Equal(names[index], Assert.IsType<SingleValuePropertyAccessNode>(clause.Expression).Property.Name);
            Assert.Equal(index % 3 == 0 ? OrderByDirection.Descending : OrderByDirection.Ascending, clause.Direction);
            clause = clause.ThenBy;
        }

        Assert.Null(clause);
        Assert.Equal(actual.OriginalString, reparsed.BuildUri(delimiter).OriginalString);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task OrderByRequests_PreserveHttpRoundTrip(bool nested, bool slash)
    {
        var model = new EdmModel();
        var type = new EdmEntityType("RoundTrip", "Node");
        type.AddKeys(type.AddStructuralProperty("ID", EdmPrimitiveTypeKind.Int32, false));
        type.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
        var children = type.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo { Name = "Children", Target = type, TargetMultiplicity = EdmMultiplicity.Many });
        var container = new EdmEntityContainer("RoundTrip", "Container");
        var nodes = container.AddEntitySet("Nodes", type);
        nodes.AddNavigationTarget(children, nodes);
        model.AddElement(type);
        model.AddElement(container);
        string ordering = string.Join(",", Enumerable.Range(0, 128).Select(index => index % 2 == 0 ? "Name desc" : "ID"));
        string query = nested ? "$expand=" + Uri.EscapeDataString("Children($orderby=" + ordering + ")") + "&$orderby=" + Uri.EscapeDataString("Name desc,ID") : "$orderby=" + Uri.EscapeDataString(ordering);
        var delimiter = slash ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var root = new Uri("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/");
        var request = new Uri(root, "Nodes?" + query);
        Task<string> receiver = Task.Run(async () =>
        {
            using var connection = await listener.AcceptTcpClientAsync(timeout.Token);
            using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
            string requestLine = (await reader.ReadLineAsync(timeout.Token))!;
            string[] parts = requestLine.Split(' ');
            Assert.Equal("GET", parts[0]);
            while (!string.IsNullOrEmpty(await reader.ReadLineAsync(timeout.Token))) { }
            var receivedUri = new Uri(root, parts[1]);
            var received = new ODataUriParser(model, root, receivedUri).ParseUri();
            byte[] body = Encoding.UTF8.GetBytes(received.BuildUri(delimiter).OriginalString);
            byte[] headers = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers, timeout.Token);
            await stream.WriteAsync(body, timeout.Token);
            return parts[1];
        }, timeout.Token);

        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
            using var response = await client.GetAsync(request, timeout.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            string actual = await response.Content.ReadAsStringAsync(timeout.Token);
            Assert.Equal(root + "Nodes?" + query, actual);
            Assert.Equal(request.PathAndQuery, await receiver);
            var reparsed = new ODataUriParser(model, root, new Uri(actual)).ParseUri();
            var clause = nested ? Assert.Single(reparsed.SelectAndExpand.SelectedItems.OfType<ExpandedNavigationSelectItem>()).OrderByOption : reparsed.OrderBy;
            for (int index = 0; index < 128; index++)
            {
                Assert.NotNull(clause);
                Assert.Equal(index % 2 == 0 ? "Name" : "ID", Assert.IsType<SingleValuePropertyAccessNode>(clause.Expression).Property.Name);
                Assert.Equal(index % 2 == 0 ? OrderByDirection.Descending : OrderByDirection.Ascending, clause.Direction);
                clause = clause.ThenBy;
            }

            Assert.Null(clause);
            if (nested)
            {
                Assert.Equal(OrderByDirection.Descending, reparsed.OrderBy.Direction);
                Assert.Equal("ID", Assert.IsType<SingleValuePropertyAccessNode>(reparsed.OrderBy.ThenBy.Expression).Property.Name);
                Assert.Null(reparsed.OrderBy.ThenBy.ThenBy);
            }
        }
        finally
        {
            listener.Stop();
            timeout.Cancel();
            await receiver;
        }
    }

    [Theory]
    [InlineData("$orderby=&$filter=ID gt 0&$select=ID,Name&$top=0&$skip=0&$count=true", false)]
    [InlineData("$orderby=Name desc,ID&$filter=ID gt 0&$select=ID,Name&$expand=Children($orderby=Name,ID desc;$top=1)&$top=1&$skip=0&$count=true", true)]
    [InlineData("$orderby=Children/$count desc,ID&$filter=ID gt 0&$select=ID&$count=true", true)]
    [InlineData("$orderby=RoundTrip.Derived/Rank desc,ID&$filter=ID gt 0&$select=ID&$count=true", true)]
    public void OrderByRequests_PreserveEmptyAndComposedOptions(string query, bool hasOrdering)
    {
        var model = new EdmModel();
        var type = new EdmEntityType("RoundTrip", "Node");
        type.AddKeys(type.AddStructuralProperty("ID", EdmPrimitiveTypeKind.Int32, false));
        type.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
        var derived = new EdmEntityType("RoundTrip", "Derived", type);
        derived.AddStructuralProperty("Rank", EdmPrimitiveTypeKind.Int32);
        var children = type.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo { Name = "Children", Target = type, TargetMultiplicity = EdmMultiplicity.Many });
        var container = new EdmEntityContainer("RoundTrip", "Container");
        var nodes = container.AddEntitySet("Nodes", type);
        nodes.AddNavigationTarget(children, nodes);
        model.AddElement(type);
        model.AddElement(derived);
        model.AddElement(container);
        var parsed = new ODataUriParser(model, this._baseUri, new Uri(this._baseUri, "Nodes?" + query)).ParseUri();
        Uri actual = parsed.BuildUri(ODataUrlKeyDelimiter.Parentheses);
        var reparsed = new ODataUriParser(model, this._baseUri, actual).ParseUri();
        Assert.Equal(actual.OriginalString, reparsed.BuildUri(ODataUrlKeyDelimiter.Parentheses).OriginalString);
        Assert.NotNull(reparsed.Filter);
        Assert.NotNull(reparsed.SelectAndExpand);
        var filter = Assert.IsType<BinaryOperatorNode>(reparsed.Filter.Expression);
        Assert.Equal(BinaryOperatorKind.GreaterThan, filter.OperatorKind);
        Assert.Equal("ID", Assert.IsType<SingleValuePropertyAccessNode>(filter.Left).Property.Name);
        Assert.Equal(0, Assert.IsType<ConstantNode>(filter.Right).Value);
        Assert.Equal(query.Contains("$select=ID,Name", StringComparison.Ordinal) ? new[] { "ID", "Name" } : new[] { "ID" }, reparsed.SelectAndExpand.SelectedItems.OfType<PathSelectItem>().Select(item => item.SelectedPath.LastSegment.Identifier));
        Assert.True(reparsed.QueryCount);
        Assert.Equal(parsed.Top, reparsed.Top);
        Assert.Equal(parsed.Skip, reparsed.Skip);
        if (hasOrdering)
        {
            Assert.Contains(query.Split('&')[0], Uri.UnescapeDataString(actual.Query));
            Assert.Equal(OrderByDirection.Descending, reparsed.OrderBy.Direction);
            Assert.Equal(OrderByDirection.Ascending, reparsed.OrderBy.ThenBy.Direction);
            Assert.Equal("ID", Assert.IsType<SingleValuePropertyAccessNode>(reparsed.OrderBy.ThenBy.Expression).Property.Name);
            Assert.Null(reparsed.OrderBy.ThenBy.ThenBy);
        }
        else
        {
            Assert.Null(reparsed.OrderBy);
            Assert.DoesNotContain("$orderby=", actual.Query);
        }

        if (query.Contains("$expand=", StringComparison.Ordinal))
        {
            var expanded = Assert.Single(reparsed.SelectAndExpand.SelectedItems.OfType<ExpandedNavigationSelectItem>());
            Assert.Equal(1, expanded.TopOption);
            Assert.Equal(OrderByDirection.Ascending, expanded.OrderByOption.Direction);
            Assert.Equal(OrderByDirection.Descending, expanded.OrderByOption.ThenBy.Direction);
            Assert.Null(expanded.OrderByOption.ThenBy.ThenBy);
        }
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifyPath()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);

        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        EntitySetSegment entitySet = (EntitySetSegment)odataUri.Path.FirstSegment;
        Assert.Equal("People", entitySet.EntitySet.Name);
        Assert.Single(odataUri.Path);
        Assert.Equal("NS.Person", odataUri.Path[0].TargetEdmType.FullTypeName());
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifyFilter()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);

        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        var binaryOperator = (BinaryOperatorNode)odataUri.Filter.Expression;
        var singleValueProperty = (SingleValuePropertyAccessNode)binaryOperator.Left;
        var singleNavigation = (SingleNavigationNode)singleValueProperty.Source;
        var constantNode = (ConstantNode)binaryOperator.Right;

        // Assert
        Assert.Equal(BinaryOperatorKind.Equal, binaryOperator.OperatorKind);
        Assert.Equal("Color", singleValueProperty.Property.Name);
        Assert.Equal("MyDog", singleNavigation.NavigationProperty.Name);
        Assert.Equal("'Brown'", constantNode.LiteralText);
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifySelectAndExpand()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$select=ID&$expand=MyDog%2CMyCat/$ref");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);

        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        var selectItems = odataUri.SelectAndExpand.SelectedItems;
        var expandedNavigationSelectItem = selectItems.Where(I => I.GetType() == typeof(ExpandedNavigationSelectItem)).OfType<ExpandedNavigationSelectItem>();
        var expandedReferenceSelectItem = selectItems.Where(I => I.GetType() == typeof(ExpandedReferenceSelectItem)).OfType<ExpandedReferenceSelectItem>();
        var pathSelectItem = selectItems.Where(I => I.GetType() == typeof(PathSelectItem)).OfType<PathSelectItem>();

        // Assert
        Assert.Single(expandedNavigationSelectItem);
        Assert.Single(expandedReferenceSelectItem);
        Assert.Equal(2, pathSelectItem.Count());

        var navigationProperty = (NavigationPropertySegment)expandedNavigationSelectItem.First().PathToNavigationProperty.FirstSegment;
        Assert.Equal("MyDog", navigationProperty.NavigationProperty.Name);

        navigationProperty = (NavigationPropertySegment)expandedReferenceSelectItem.First().PathToNavigationProperty.FirstSegment;
        Assert.Equal("MyCat", navigationProperty.NavigationProperty.Name);
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifyOrderBy()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);

        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        var orderby = (SingleValuePropertyAccessNode)odataUri.OrderBy.Expression;
        Assert.Equal("ID", orderby.Property.Name);
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifyTop()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        Assert.Equal(odataUri.Top, 1);
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifySkip()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        Assert.Equal(odataUri.Skip, 2);
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifyCount()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        Assert.Equal(odataUri.QueryCount, true);
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifySearch()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        var searchTermNode = (SearchTermNode)odataUri.Search.Expression;
        Assert.Equal("FA", searchTermNode.Text);
    }

    [Fact]
    public void ODataUriBuilderWithEntitySet_VerifyBuiltUri()
    {
        // Arrange
        var fullUri = new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        var actualUri = odataUri.BuildUri(ODataUrlKeyDelimiter.Parentheses);
        Assert.Equal(new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID%2CMyCat&$expand=MyDog%2CMyCat%2F%24ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA"), actualUri);

        actualUri = odataUri.BuildUri(ODataUrlKeyDelimiter.Slash);
        Assert.Equal(new Uri("http://localhost/People?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID%2CMyCat&$expand=MyDog%2CMyCat%2F%24ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA"), actualUri);
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderWithKeySegment_VerifyPath(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        var entitySet = (EntitySetSegment)odataUri.Path.FirstSegment;
        var keySegment = (KeySegment)odataUri.Path.LastSegment;
        IEnumerable<KeyValuePair<string, object>> keyValuePairs = keySegment.Keys;

        // Assert
        Assert.Equal(2, odataUri.Path.Count);
        Assert.Equal("People", entitySet.EntitySet.Name);
        Assert.All(keySegment.Keys, kvp =>
        {
            Assert.Equal("ID", kvp.Key);
            Assert.Equal(1, kvp.Value);
        });
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderForEntityWithKeySegment_VerifyFilter(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        var binaryOperator = (BinaryOperatorNode)odataUri.Filter.Expression;
        var singleValueProperty = (SingleValuePropertyAccessNode)binaryOperator.Left;
        var singleNavigation = (SingleNavigationNode)singleValueProperty.Source;
        var constantNode = (ConstantNode)binaryOperator.Right;

        // Assert
        Assert.Equal(BinaryOperatorKind.Equal, binaryOperator.OperatorKind);
        Assert.Equal("Color", singleValueProperty.Property.Name);
        Assert.Equal("MyDog", singleNavigation.NavigationProperty.Name);
        Assert.Equal("'Brown'", constantNode.LiteralText);
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderForEntityWithKeySegment_VerifySelectAndExpand(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        IEnumerable<SelectItem> selectItems = odataUri.SelectAndExpand.SelectedItems;
        IEnumerable<ExpandedNavigationSelectItem> expandedNavigationSelectItem = selectItems.Where(I => I.GetType() == typeof(ExpandedNavigationSelectItem)).OfType<ExpandedNavigationSelectItem>();
        IEnumerable<ExpandedReferenceSelectItem> expandedReferenceSelectItem = selectItems.Where(I => I.GetType() == typeof(ExpandedReferenceSelectItem)).OfType<ExpandedReferenceSelectItem>();
        IEnumerable<PathSelectItem> pathSelectItem = selectItems.Where(I => I.GetType() == typeof(PathSelectItem)).OfType<PathSelectItem>();

        // Assert
        Assert.Single(expandedNavigationSelectItem);
        Assert.Single(expandedReferenceSelectItem);
        Assert.Equal(2, pathSelectItem.Count());

        var navigationProperty = (NavigationPropertySegment)expandedNavigationSelectItem.First().PathToNavigationProperty.FirstSegment;
        Assert.Equal("MyDog", navigationProperty.NavigationProperty.Name);

        navigationProperty = (NavigationPropertySegment)expandedReferenceSelectItem.First().PathToNavigationProperty.FirstSegment;
        Assert.Equal("MyCat", navigationProperty.NavigationProperty.Name);
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderForEntityWithKeySegment_VerifyOrderBy(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        var orderby = (SingleValuePropertyAccessNode)odataUri.OrderBy.Expression;

        // Assert
        Assert.Equal("ID", orderby.Property.Name);
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderForEntityWithKeySegment_VerifyTop(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        Assert.Equal(odataUri.Top, 1);
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderForEntityWithKeySegment_VerifySkip(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        Assert.Equal(odataUri.Skip, 2);
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderForEntityWithKeySegment_VerifyCount(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        Assert.Equal(odataUri.QueryCount, true);
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderForEntityWithKeySegment_VerifySearch(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        var searchTermNode = (SearchTermNode)odataUri.Search.Expression;
        Assert.Equal("FA", searchTermNode.Text);
    }

    [Theory]
    [InlineData("http://localhost/People(1)", "Parentheses")]
    [InlineData("http://localhost/People/1", "Slash")]
    public void ODataUriBuilderForEntityWithKeySegment_VerifyBuildUri(string baseUrlPart, string urlKeyDelimiter)
    {
        // Arrange
        var fullUri = new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID&$expand=MyDog%2CMyCat/$ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, fullUri);
        odataUriParser.UrlKeyDelimiter = urlKeyDelimiter == "Slash" ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;

        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        // Assert
        var actualUri = odataUri.BuildUri(odataUriParser.UrlKeyDelimiter);
        Assert.Equal(new Uri($"{baseUrlPart}?$filter=MyDog%2FColor%20eq%20%27Brown%27&$select=ID%2CMyCat&$expand=MyDog%2CMyCat%2F%24ref&$orderby=ID&$top=1&$skip=2&$count=true&$search=FA"), actualUri);
    }

    [Fact]
    public void RelativeUriBuildWithEmptyQueryOptions()
    {
        // Arrange
        var queryUri = new Uri("People", UriKind.Relative);
        var odataUriParser = new ODataUriParser(this.GetModel(), queryUri);
        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        var actualUri = odataUri.BuildUri(ODataUrlKeyDelimiter.Parentheses);

        // Assert
        Assert.Equal(queryUri, actualUri);
    }

    [Fact]
    public void AbsoluteUriBuildWithEmptyQueryOptions()
    {
        var queryUri = new Uri("http://localhost/People");
        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, queryUri);
        odataUriParser.UrlKeyDelimiter = ODataUrlKeyDelimiter.Parentheses;
        odataUriParser.Settings.MaximumExpansionCount = this._settings.MaximumExpansionCount;
        odataUriParser.Settings.MaximumExpansionDepth = this._settings.MaximumExpansionDepth;

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();

        var actualUri = odataUri.BuildUri(ODataUrlKeyDelimiter.Parentheses);

        // Assert
        Assert.Equal(queryUri, actualUri);
    }

    [Theory]
    [InlineData("?$filter=Status eq 'Deleted'", true)]
    [InlineData("?$filter=Status eq 'Deleted'", false)]
    [InlineData("?$filter='Deleted' eq Status", true)]
    [InlineData("?$filter='Deleted' eq Status", false)]
    public void BuildUriWithStringAsEnumResolverBuildsEnumLiteralCorrectly(string queryUriString, bool useStringAsEnumResolver)
    {
        var queryUri = new Uri($"http://localhost/People{queryUriString}");

        var odataUriParser = new ODataUriParser(this.GetModel(), _baseUri, queryUri);
        if (useStringAsEnumResolver)
        {
            odataUriParser.Resolver = new StringAsEnumResolver();
        }

        // Act
        ODataUri odataUri = odataUriParser.ParseUri();
        var actualUri = odataUri.BuildUri(ODataUrlKeyDelimiter.Slash);

        // Assert
        Assert.Equal(Uri.UnescapeDataString(queryUri.ToString()), Uri.UnescapeDataString(actualUri.ToString()));
        Assert.Equal(queryUriString, Uri.UnescapeDataString(actualUri.Query));
    }

    #region Private

    private EdmModel GetModel()
    {
        EdmModel model = new EdmModel();

        EdmEnumType edmEnumType = new EdmEnumType("NS", "ItemStatus");
        edmEnumType.AddMember("Active", new EdmEnumMemberValue(0));
        edmEnumType.AddMember("Deleted", new EdmEnumMemberValue(1));
        model.AddElement(edmEnumType);

        EdmEntityType edmEntityType = new EdmEntityType("NS", "Person");
        edmEntityType.AddKeys(edmEntityType.AddStructuralProperty("ID", EdmPrimitiveTypeKind.Int32));
        edmEntityType.AddStructuralProperty("Color", EdmPrimitiveTypeKind.String);
        edmEntityType.AddStructuralProperty("FA", EdmPrimitiveTypeKind.String);
        edmEntityType.AddStructuralProperty("Status", new EdmEnumTypeReference(edmEnumType, false));
        edmEntityType.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo { Name = "MyDog", TargetMultiplicity = EdmMultiplicity.ZeroOrOne, Target = edmEntityType });
        edmEntityType.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo { Name = "MyCat", TargetMultiplicity = EdmMultiplicity.ZeroOrOne, Target = edmEntityType });
        model.AddElement(edmEntityType);
        EdmEntityContainer container = new EdmEntityContainer("NS", "EntityContainer");
        model.AddElement(container);
        container.AddEntitySet("People", edmEntityType);

        return model;
    }

    #endregion
}
