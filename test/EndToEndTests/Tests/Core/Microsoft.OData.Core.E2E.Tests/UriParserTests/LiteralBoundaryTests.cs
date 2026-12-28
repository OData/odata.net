//---------------------------------------------------------------------
// <copyright file="LiteralBoundaryTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;

namespace Microsoft.OData.Core.E2E.Tests.UriParserTests;

public class LiteralBoundaryTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    public void BracedGuidPreservesValueAndOtherOptionsAcrossUriRoundTrip(int depth)
    {
        var model = new EdmModel();
        var type = new EdmEntityType("Tests", "Item");
        type.AddKeys(type.AddStructuralProperty("ID", EdmPrimitiveTypeKind.Guid, false));
        var container = new EdmEntityContainer("Tests", "Container");
        container.AddEntitySet("Items", type);
        model.AddElement(type);
        model.AddElement(container);
        const string literal = "{1eab3456-1234-4abc-abcd-00000f000000}";
        string filter = new string('(', depth) + "ID in (" + literal + ")" + new string(')', depth);
        var root = new Uri("http://host/odata/");
        var parser = new ODataUriParser(model, root, new Uri(root, "Items?$filter=" + Uri.EscapeDataString(filter) + "&$select=ID&$orderby=ID&$top=1&$count=true"));

        var parsed = parser.ParseUri();
        var expression = Assert.IsType<InNode>(parsed.Filter.Expression);
        var collection = Assert.IsType<CollectionConstantNode>(expression.Right);
        var constant = Assert.IsType<ConstantNode>(Assert.Single(collection.Items));
        Assert.Equal(Guid.Parse("1eab3456-1234-4abc-abcd-00000f000000"), Assert.IsType<Guid>(constant.Value));
        Assert.Equal(literal, constant.LiteralText);
        Assert.Equal(EdmPrimitiveTypeKind.Guid, collection.ItemType.PrimitiveKind());
        Assert.Equal("ID", Assert.IsType<SingleValuePropertyAccessNode>(expression.Left).Property.Name);
        Assert.Equal("ID", Assert.IsType<SingleValuePropertyAccessNode>(parsed.OrderBy.Expression).Property.Name);
        Assert.Equal("ID", Assert.IsType<PathSelectItem>(Assert.Single(parsed.SelectAndExpand.SelectedItems)).SelectedPath.LastSegment.Identifier);
        Assert.Equal(1, parsed.Top);
        Assert.True(parsed.QueryCount);

        Uri rebuilt = parsed.BuildUri(ODataUrlKeyDelimiter.Parentheses);
        var reparsed = new ODataUriParser(model, root, rebuilt).ParseUri();
        var reparsedExpression = Assert.IsType<InNode>(reparsed.Filter.Expression);
        var reparsedCollection = Assert.IsType<CollectionConstantNode>(reparsedExpression.Right);
        var reparsedConstant = Assert.IsType<ConstantNode>(Assert.Single(reparsedCollection.Items));
        Assert.Equal(Guid.Parse("1eab3456-1234-4abc-abcd-00000f000000"), Assert.IsType<Guid>(reparsedConstant.Value));
        Assert.Equal(literal, reparsedConstant.LiteralText);
        Assert.Equal(rebuilt, reparsed.BuildUri(ODataUrlKeyDelimiter.Parentheses));
    }
}
