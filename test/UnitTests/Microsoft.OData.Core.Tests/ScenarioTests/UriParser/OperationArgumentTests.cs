//---------------------------------------------------------------------
// <copyright file="OperationArgumentTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Linq;
using Microsoft.OData.Core;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Xunit;

namespace Microsoft.OData.Tests.ScenarioTests.UriParser
{
    public class OperationArgumentTests
    {
        [Theory]
        [InlineData("", 0, 0)]
        [InlineData("", 1, 0)]
        [InlineData("", 16, 1)]
        [InlineData("", 1024, 1)]
        [InlineData("", 3, 8)]
        [InlineData("Items(1)/NS.", 3, 1)]
        [InlineData("Items(1)/NS.DerivedItem/NS.", 3, 1)]
        public void FlagCollectionsPreserveItemsAndQueryOptionsAcrossUriRoundTrip(string prefix, int count, int aliasDepth)
        {
            var model = new EdmModel();
            var color = new EdmEnumType("NS", "Color", isFlags: true);
            color.AddMember("Red", new EdmEnumMemberValue(1));
            color.AddMember("Blue", new EdmEnumMemberValue(2));
            var item = new EdmEntityType("NS", "Item");
            item.AddKeys(item.AddStructuralProperty("ID", EdmPrimitiveTypeKind.Int32, false));
            var related = item.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo { Name = "Related", Target = item, TargetMultiplicity = EdmMultiplicity.Many });
            var derived = new EdmEntityType("NS", "DerivedItem", item);
            var container = new EdmEntityContainer("NS", "Default");
            var items = container.AddEntitySet("Items", item);
            items.AddNavigationTarget(related, items);
            var function = new EdmFunction("NS", "Find", EdmCoreModel.GetCollection(new EdmEntityTypeReference(item, false)), prefix.Length != 0, null, true);
            if (prefix.Length != 0)
            {
                function.AddParameter("bindingParameter", new EdmEntityTypeReference(item, false));
            }

            function.AddParameter("colors", EdmCoreModel.GetCollection(new EdmEnumTypeReference(color, false)));
            model.AddElement(color);
            model.AddElement(item);
            model.AddElement(derived);
            model.AddElement(function);
            model.AddElement(container);
            if (prefix.Length == 0)
            {
                container.AddFunctionImport(function);
            }
            string values = "[" + string.Join(",", Enumerable.Repeat("'Red,Blue'", count)) + "]";
            string aliases = "";
            for (int index = 0; index < aliasDepth; index++)
            {
                aliases += "&@p" + index + "=" + (index + 1 == aliasDepth ? values : "@p" + (index + 1));
            }

            var root = new Uri("http://host/odata/");
            string query = "$select=ID&$expand=Related($select=ID)&$filter=Related/any(r:r/ID gt 0)&$orderby=ID desc&$top=2&$skip=1&$count=true";
            var parser = new ODataUriParser(model, root, new Uri(root, prefix + "Find(colors=" + (aliasDepth == 0 ? values : "@p0") + ")?" + query + aliases));

            var parsed = parser.ParseUri();
            var parameters = prefix.Length == 0 ? Assert.IsType<OperationImportSegment>(parsed.Path.LastSegment).Parameters : Assert.IsType<OperationSegment>(parsed.Path.LastSegment).Parameters;
            object value = aliasDepth == 0 ? Assert.Single(parameters).Value : parser.ParameterAliasNodes["@p" + (aliasDepth - 1)];
            var collection = Assert.IsType<CollectionConstantNode>(value);
            Assert.Equal("NS.Color", collection.ItemType.FullName());
            Assert.Equal(values, collection.LiteralText.ToString());
            Assert.Equal(count, collection.Items.Count);
            foreach (var node in collection.Items)
            {
                var constant = Assert.IsType<ConstantNode>(node);
                var enumValue = Assert.IsType<ODataEnumValue>(constant.Value);
                Assert.Equal("3", enumValue.Value);
                Assert.Equal("NS.Color", enumValue.TypeName);
                Assert.Equal("'Red,Blue'", constant.LiteralText);
            }

            Assert.Equal(2, parsed.Top);
            Assert.Equal(1, parsed.Skip);
            Assert.True(parsed.QueryCount);
            Assert.IsType<AnyNode>(parsed.Filter.Expression);
            Assert.Equal(OrderByDirection.Descending, parsed.OrderBy.Direction);
            Assert.Contains(parsed.SelectAndExpand.SelectedItems, selected => selected is ExpandedNavigationSelectItem);
            Uri rebuilt = parsed.BuildUri(ODataUrlKeyDelimiter.Parentheses);
            var nextParser = new ODataUriParser(model, root, rebuilt);
            var reparsed = nextParser.ParseUri();
            Assert.Equal(parsed.Top, reparsed.Top);
            Assert.Equal(parsed.Skip, reparsed.Skip);
            Assert.Equal(parsed.QueryCount, reparsed.QueryCount);
            Assert.Equal(parsed.OrderBy.Direction, reparsed.OrderBy.Direction);
            Assert.Equal(Assert.IsType<SingleValuePropertyAccessNode>(parsed.OrderBy.Expression).Property, Assert.IsType<SingleValuePropertyAccessNode>(reparsed.OrderBy.Expression).Property);
            Assert.Null(reparsed.OrderBy.ThenBy);
            var originalFilter = Assert.IsType<AnyNode>(parsed.Filter.Expression);
            var reparsedFilter = Assert.IsType<AnyNode>(reparsed.Filter.Expression);
            Assert.Equal(Assert.IsType<CollectionNavigationNode>(originalFilter.Source).NavigationProperty, Assert.IsType<CollectionNavigationNode>(reparsedFilter.Source).NavigationProperty);
            Assert.Equal(originalFilter.CurrentRangeVariable.Name, reparsedFilter.CurrentRangeVariable.Name);
            var originalBody = Assert.IsType<BinaryOperatorNode>(originalFilter.Body);
            var reparsedBody = Assert.IsType<BinaryOperatorNode>(reparsedFilter.Body);
            Assert.Equal(originalBody.OperatorKind, reparsedBody.OperatorKind);
            Assert.Equal(Assert.IsType<SingleValuePropertyAccessNode>(originalBody.Left).Property, Assert.IsType<SingleValuePropertyAccessNode>(reparsedBody.Left).Property);
            Assert.Equal(Assert.IsType<ConstantNode>(originalBody.Right).Value, Assert.IsType<ConstantNode>(reparsedBody.Right).Value);
            Assert.Equal(parsed.SelectAndExpand.AllSelected, reparsed.SelectAndExpand.AllSelected);
            Assert.Equal(parsed.SelectAndExpand.SelectedItems.Count(), reparsed.SelectAndExpand.SelectedItems.Count());
            var originalSelection = Assert.IsType<PathSelectItem>(Assert.Single(parsed.SelectAndExpand.SelectedItems, selected => selected is PathSelectItem));
            var reparsedSelection = Assert.IsType<PathSelectItem>(Assert.Single(reparsed.SelectAndExpand.SelectedItems, selected => selected is PathSelectItem));
            Assert.Equal(originalSelection.SelectedPath.Select(segment => segment.Identifier), reparsedSelection.SelectedPath.Select(segment => segment.Identifier));
            var originalExpansion = Assert.IsType<ExpandedNavigationSelectItem>(Assert.Single(parsed.SelectAndExpand.SelectedItems, selected => selected is ExpandedNavigationSelectItem));
            var reparsedExpansion = Assert.IsType<ExpandedNavigationSelectItem>(Assert.Single(reparsed.SelectAndExpand.SelectedItems, selected => selected is ExpandedNavigationSelectItem));
            Assert.Equal(originalExpansion.PathToNavigationProperty.Select(segment => segment.Identifier), reparsedExpansion.PathToNavigationProperty.Select(segment => segment.Identifier));
            Assert.Equal(originalExpansion.SelectAndExpand.AllSelected, reparsedExpansion.SelectAndExpand.AllSelected);
            var originalNestedSelection = Assert.IsType<PathSelectItem>(Assert.Single(originalExpansion.SelectAndExpand.SelectedItems));
            var reparsedNestedSelection = Assert.IsType<PathSelectItem>(Assert.Single(reparsedExpansion.SelectAndExpand.SelectedItems));
            Assert.Equal(originalNestedSelection.SelectedPath.Select(segment => segment.Identifier), reparsedNestedSelection.SelectedPath.Select(segment => segment.Identifier));
            Assert.Equal(rebuilt, reparsed.BuildUri(ODataUrlKeyDelimiter.Parentheses));
            var nextParameters = prefix.Length == 0 ? Assert.IsType<OperationImportSegment>(reparsed.Path.LastSegment).Parameters : Assert.IsType<OperationSegment>(reparsed.Path.LastSegment).Parameters;
            object nextValue = aliasDepth == 0 ? Assert.Single(nextParameters).Value : nextParser.ParameterAliasNodes["@p" + (aliasDepth - 1)];
            Assert.Equal(values, Assert.IsType<CollectionConstantNode>(nextValue).LiteralText.ToString());
            Assert.Same(parsed.Path, parser.ParsePath());
        }

        [Theory]
        [InlineData("Enum", false, false)]
        [InlineData("Enum", true, false)]
        [InlineData("Enum", false, true)]
        [InlineData("Primitive", false, false)]
        [InlineData("Primitive", true, false)]
        [InlineData("Primitive", true, true)]
        [InlineData("Definition", false, false)]
        [InlineData("Definition", true, false)]
        [InlineData("Definition", false, true)]
        public void ReusedCollectionAliasRejectsEveryIncompatibleTargetAndCanBeRetried(string kind, bool reverse, bool empty)
        {
            var model = new EdmModel();
            var color = new EdmEnumType("NS", "Color", isFlags: true);
            var shade = new EdmEnumType("NS", "Shade", isFlags: true);
            color.AddMember("Red", new EdmEnumMemberValue(1));
            shade.AddMember("Red", new EdmEnumMemberValue(1));
            color.AddMember("Blue", new EdmEnumMemberValue(2));
            shade.AddMember("Blue", new EdmEnumMemberValue(2));
            var firstDefinition = new EdmTypeDefinition("NS", "First", EdmPrimitiveTypeKind.Int32);
            var secondDefinition = new EdmTypeDefinition("NS", "Second", EdmPrimitiveTypeKind.Int64);
            model.AddElement(color);
            model.AddElement(shade);
            model.AddElement(firstDefinition);
            model.AddElement(secondDefinition);
            IEdmTypeReference first = EdmCoreModel.Instance.GetInt32(false);
            IEdmTypeReference second = EdmCoreModel.Instance.GetInt64(false);
            if (kind == "Enum")
            {
                first = new EdmEnumTypeReference(color, false);
                second = new EdmEnumTypeReference(shade, false);
            }
            else if (kind == "Definition")
            {
                first = new EdmTypeDefinitionReference(firstDefinition, false);
                second = new EdmTypeDefinitionReference(secondDefinition, false);
            }

            var firstCollection = EdmCoreModel.GetCollection(first);
            var secondCollection = EdmCoreModel.GetCollection(second);
            var function = new EdmFunction("NS", "Check", EdmCoreModel.Instance.GetBoolean(false));
            function.AddParameter("a", firstCollection);
            function.AddParameter("b", secondCollection);
            var container = new EdmEntityContainer("NS", "Default");
            container.AddFunctionImport(function);
            model.AddElement(function);
            model.AddElement(container);
            string literal = kind == "Enum" ? "['Red,Blue']" : "[1]";
            if (empty)
            {
                literal = "[]";
            }
            string arguments = reverse ? "b=@x,a=@last" : "a=@x,b=@last";
            var parser = new ODataUriParser(model, new Uri("Check(" + arguments + ")?@x=" + literal + "&@last=@middle&@middle=@x", UriKind.Relative));
            string expected = Error.Format(SRResources.MetadataBinder_CannotConvertToType, reverse ? secondCollection.FullName() : firstCollection.FullName(), reverse ? firstCollection.FullName() : secondCollection.FullName());

            for (int attempt = 0; attempt < 2; attempt++)
            {
                var exception = Assert.Throws<ODataException>(() => parser.ParsePath());
                Assert.Equal(expected, exception.Message);
            }

            var validParser = new ODataUriParser(model, new Uri("Check(a=@x,b=@y)?@x=" + literal + "&@y=" + literal, UriKind.Relative));
            var segment = Assert.IsType<OperationImportSegment>(validParser.ParsePath().LastSegment);
            Assert.True(firstCollection.IsEquivalentTo(Assert.IsType<ParameterAliasCollectionNode>(segment.Parameters.Single(parameter => parameter.Name == "a").Value).CollectionType));
            Assert.True(secondCollection.IsEquivalentTo(Assert.IsType<ParameterAliasCollectionNode>(segment.Parameters.Single(parameter => parameter.Name == "b").Value).CollectionType));
            Assert.Equal(empty ? 0 : 1, Assert.IsType<CollectionConstantNode>(validParser.ParameterAliasNodes["@y"]).Items.Count);
        }

        [Theory]
        [InlineData(false, "[]")]
        [InlineData(true, "[]")]
        [InlineData(false, "[1]")]
        [InlineData(true, "[1]")]
        public void ReusedCollectionAliasChecksElementNullabilityEvenWithoutNullElements(bool reverse, string literal)
        {
            var model = new EdmModel();
            var function = new EdmFunction("NS", "Check", EdmCoreModel.Instance.GetBoolean(false));
            function.AddParameter("a", EdmCoreModel.GetCollection(EdmCoreModel.Instance.GetInt32(true)));
            function.AddParameter("b", EdmCoreModel.GetCollection(EdmCoreModel.Instance.GetInt32(false)));
            var container = new EdmEntityContainer("NS", "Default");
            container.AddFunctionImport(function);
            model.AddElement(function);
            model.AddElement(container);
            var parser = new ODataUriParser(model, new Uri("Check(" + (reverse ? "b=@x,a=@x" : "a=@x,b=@x") + ")?@x=" + literal, UriKind.Relative));

            var exception = Assert.Throws<ODataException>(() => parser.ParsePath());

            Assert.Equal(Error.Format(SRResources.MetadataBinder_CannotConvertToType, "Collection(Edm.Int32)", "Collection(Edm.Int32)"), exception.Message);
        }

        [Theory]
        [InlineData("''", false)]
        [InlineData("' '", false)]
        [InlineData("',Red'", false)]
        [InlineData("'Red,'", false)]
        [InlineData("'Red,Blue,Unknown'", false)]
        [InlineData("'Red,Blue,2'", true)]
        [InlineData("'Red,Blue,'", true)]
        [InlineData("'Red,Blue,,Red'", true)]
        public void InvalidFlagsPreserveTheRejectedLiteralAndDoNotPoisonTheNextParser(string literal, bool collection)
        {
            var model = new EdmModel();
            var color = new EdmEnumType("NS", "Color", isFlags: true);
            color.AddMember("Red", new EdmEnumMemberValue(1));
            color.AddMember("Blue", new EdmEnumMemberValue(2));
            var function = new EdmFunction("NS", "Check", EdmCoreModel.Instance.GetBoolean(false));
            var type = new EdmEnumTypeReference(color, false);
            function.AddParameter("value", collection ? EdmCoreModel.GetCollection(type) : type);
            var container = new EdmEntityContainer("NS", "Default");
            container.AddFunctionImport(function);
            model.AddElement(color);
            model.AddElement(function);
            model.AddElement(container);
            string value = collection ? "['Red'," + literal + "]" : literal;
            var parser = new ODataUriParser(model, new Uri("Check(value=@value)?@value=" + value, UriKind.Relative));

            var exception = Assert.Throws<ODataException>(() => parser.ParsePath());
            Assert.Equal(Error.Format(SRResources.Binder_IsNotValidEnumConstant, literal), exception.Message);

            var nextParser = new ODataUriParser(model, new Uri("Check(value=@value)?@value=" + (collection ? "['Red,Blue']" : "'Red,Blue'"), UriKind.Relative));
            Assert.IsType<OperationImportSegment>(nextParser.ParsePath().LastSegment);
            var constant = collection ? Assert.IsType<ConstantNode>(Assert.Single(Assert.IsType<CollectionConstantNode>(nextParser.ParameterAliasNodes["@value"]).Items)) : Assert.IsType<ConstantNode>(nextParser.ParameterAliasNodes["@value"]);
            Assert.Equal("3", Assert.IsType<ODataEnumValue>(constant.Value).Value);
        }

        [Theory]
        [InlineData("[]", false, 0)]
        [InlineData("[]", true, 0)]
        [InlineData("[null]", true, 1)]
        [InlineData("['Red,Blue',null,'Red,Blue']", false, 3)]
        [InlineData("['Red,Blue',null,'Red,Blue']", true, 3)]
        [InlineData("[1,2,1]", false, 3)]
        [InlineData("[1,2,1]", true, 3)]
        public void NullableEnumCollectionsPreserveNullEmptyAndNumericCompatibility(string literal, bool alias, int count)
        {
            var model = new EdmModel();
            var color = new EdmEnumType("NS", "Color", isFlags: true);
            color.AddMember("Red", new EdmEnumMemberValue(1));
            color.AddMember("Blue", new EdmEnumMemberValue(2));
            var function = new EdmFunction("NS", "Check", EdmCoreModel.Instance.GetBoolean(false));
            function.AddParameter("values", EdmCoreModel.GetCollection(new EdmEnumTypeReference(color, true)));
            var container = new EdmEntityContainer("NS", "Default");
            container.AddFunctionImport(function);
            model.AddElement(color);
            model.AddElement(function);
            model.AddElement(container);
            string path = alias ? "Check(values=@values)?@values=" + literal : "Check(values=" + literal + ")";
            var parser = new ODataUriParser(model, new Uri(path, UriKind.Relative));

            var segment = Assert.IsType<OperationImportSegment>(parser.ParsePath().LastSegment);
            var collection = Assert.IsType<CollectionConstantNode>(alias ? parser.ParameterAliasNodes["@values"] : Assert.Single(segment.Parameters).Value);

            Assert.Equal(count, collection.Items.Count);
            Assert.Equal("NS.Color", collection.ItemType.FullName());
            Assert.True(collection.ItemType.IsNullable);
            Assert.Equal(literal, collection.LiteralText.ToString());
            if (literal.Contains("null", StringComparison.Ordinal))
            {
                var nullItem = Assert.Single(collection.Items.Cast<ConstantNode>(), node => node.Value == null);
                Assert.Equal("null", nullItem.LiteralText);
                Assert.Equal("NS.Color", nullItem.TypeReference.FullName());
            }

            if (count == 3)
            {
                string expected = literal.Contains("Red,Blue", StringComparison.Ordinal) ? "3" : "1";
                Assert.Equal(expected, Assert.IsType<ODataEnumValue>(Assert.IsType<ConstantNode>(collection.Items.First()).Value).Value);
                Assert.Equal(expected, Assert.IsType<ODataEnumValue>(Assert.IsType<ConstantNode>(collection.Items.Last()).Value).Value);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TypeDefinitionAliasesCanBeReusedWithEquivalentUnderlyingTypes(bool primitiveTarget)
        {
            var model = new EdmModel();
            var first = new EdmTypeDefinition("NS", "First", EdmPrimitiveTypeKind.Int32);
            var second = new EdmTypeDefinition("NS", "Second", EdmPrimitiveTypeKind.Int32);
            var firstCollection = EdmCoreModel.GetCollection(new EdmTypeDefinitionReference(first, false));
            IEdmTypeReference target = new EdmTypeDefinitionReference(second, false);
            if (primitiveTarget)
            {
                target = EdmCoreModel.Instance.GetInt32(false);
            }

            var function = new EdmFunction("NS", "Check", EdmCoreModel.Instance.GetBoolean(false));
            function.AddParameter("a", firstCollection);
            function.AddParameter("b", EdmCoreModel.GetCollection(target));
            var container = new EdmEntityContainer("NS", "Default");
            container.AddFunctionImport(function);
            model.AddElement(first);
            model.AddElement(second);
            model.AddElement(function);
            model.AddElement(container);
            var parser = new ODataUriParser(model, new Uri("Check(a=@x,b=@x)?@x=[1,2,1]", UriKind.Relative));

            var segment = Assert.IsType<OperationImportSegment>(parser.ParsePath().LastSegment);

            Assert.All(segment.Parameters, parameter => Assert.True(firstCollection.IsEquivalentTo(Assert.IsType<ParameterAliasCollectionNode>(parameter.Value).CollectionType)));
            Assert.Equal(new object[] { 1, 2, 1 }, Assert.IsType<CollectionConstantNode>(parser.ParameterAliasNodes["@x"]).Items.Cast<ConstantNode>().Select(node => node.Value));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StructuredCollectionAliasesKeepDerivedValuesAndUntypedCompatibility(bool untypedTarget)
        {
            var model = new EdmModel();
            var address = new EdmComplexType("NS", "Address");
            address.AddStructuralProperty("City", EdmPrimitiveTypeKind.String);
            var derived = new EdmComplexType("NS", "DetailedAddress", address);
            derived.AddStructuralProperty("Street", EdmPrimitiveTypeKind.String);
            var addresses = EdmCoreModel.GetCollection(new EdmComplexTypeReference(address, false));
            var function = new EdmFunction("NS", "Check", EdmCoreModel.Instance.GetBoolean(false));
            function.AddParameter("a", addresses);
            function.AddParameter("b", untypedTarget ? EdmCoreModel.Instance.GetUntyped() : addresses);
            var container = new EdmEntityContainer("NS", "Default");
            container.AddFunctionImport(function);
            model.AddElement(address);
            model.AddElement(derived);
            model.AddElement(function);
            model.AddElement(container);
            const string literal = "[{\"@odata.type\":\"#NS.DetailedAddress\",\"City\":\"Redmond\",\"Street\":\"Pine\"}]";
            var parser = new ODataUriParser(model, new Uri("Check(a=@x,b=@x)?@x=" + Uri.EscapeDataString(literal), UriKind.Relative));

            var segment = Assert.IsType<OperationImportSegment>(parser.ParsePath().LastSegment);
            var collection = Assert.IsType<CollectionConstantNode>(parser.ParameterAliasNodes["@x"]);
            var converted = Assert.IsType<ConvertNode>(Assert.Single(collection.Items));
            var resource = Assert.IsType<ResourceConstantNode>(converted.Source);

            Assert.All(segment.Parameters, parameter => Assert.True(addresses.IsEquivalentTo(Assert.IsType<ParameterAliasCollectionNode>(parameter.Value).CollectionType)));
            Assert.Equal("NS.Address", converted.TypeReference.FullName());
            Assert.Equal("NS.DetailedAddress", resource.TypeReference.FullName());
            Assert.Equal("Redmond", Assert.IsType<ConstantNode>(resource.Properties.Single(property => property.Key == "City").Value).Value);
            Assert.Equal("Pine", Assert.IsType<ConstantNode>(resource.Properties.Single(property => property.Key == "Street").Value).Value);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(8, false)]
        [InlineData(29, false)]
        [InlineData(30, true)]
        [InlineData(64, true)]
        public void CollectionAliasChainsRespectTheConfiguredBindingLimit(int depth, bool rejected)
        {
            var model = new EdmModel();
            var function = new EdmFunction("NS", "Check", EdmCoreModel.Instance.GetBoolean(false));
            function.AddParameter("a", EdmCoreModel.GetCollection(EdmCoreModel.Instance.GetInt32(false)));
            function.AddParameter("b", EdmCoreModel.GetCollection(EdmCoreModel.Instance.GetInt32(false)));
            var container = new EdmEntityContainer("NS", "Default");
            container.AddFunctionImport(function);
            model.AddElement(function);
            model.AddElement(container);
            string query = "";
            for (int index = 0; index <= depth; index++)
            {
                query += (index == 0 ? "?" : "&") + "@p" + index + "=" + (index == depth ? "[1,2,1]" : "@p" + (index + 1));
            }

            var parser = new ODataUriParser(model, new Uri("Check(a=@p0,b=@p0)" + query, UriKind.Relative)) { Settings = { FilterLimit = 32 } };
            if (rejected)
            {
                var exception = Assert.Throws<ODataException>(() => parser.ParsePath());
                Assert.Equal(SRResources.UriQueryExpressionParser_TooDeep, exception.Message);
            }
            else
            {
                var segment = Assert.IsType<OperationImportSegment>(parser.ParsePath().LastSegment);
                Assert.All(segment.Parameters, parameter => Assert.Equal("Edm.Int32", Assert.IsType<ParameterAliasCollectionNode>(parameter.Value).ItemType.FullName()));
                Assert.Equal(new object[] { 1, 2, 1 }, Assert.IsType<CollectionConstantNode>(parser.ParameterAliasNodes["@p" + depth]).Items.Cast<ConstantNode>().Select(node => node.Value));
            }
        }
    }
}
