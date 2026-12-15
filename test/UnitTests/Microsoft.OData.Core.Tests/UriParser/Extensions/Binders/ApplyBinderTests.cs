//---------------------------------------------------------------------
// <copyright file="ApplyBinderTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.OData.Edm;
using Microsoft.OData.Tests.UriParser.Binders;
using Microsoft.OData.UriParser;
using Microsoft.OData.UriParser.Aggregation;
using Xunit;

namespace Microsoft.OData.Tests.UriParser.Extensions.Binders
{
    public class ApplyBinderTests
    {
        [Fact]
        public void GroupByEnumeratesPropertiesOnce()
        {
            var source = new CountingList<EndPathToken> { RejectRepeatedEnumeration = true };
            source.Add(new EndPathToken("Address", null));
            source.Add(new EndPathToken("Address", null));
            var token = new GroupByToken(source, null);
            var binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            GroupByTransformationNode result = Assert.IsType<GroupByTransformationNode>(Assert.Single(binder.BindApply(new[] { token }).Transformations));
            Assert.Equal(2, result.GroupingProperties.Count());
            Assert.Equal(1, source.Enumerations);
        }

        [Fact]
        public void GroupByIndexesSiblingLookupOnce()
        {
            var properties = new CountingList<GroupByPropertyNode>();
            for (int i = 0; i < 256; i++)
            {
                properties.Add(new GroupByPropertyNode("Other" + i, null));
            }

            var parent = new SingleValueOpenPropertyAccessNode(FakeBindMethods.FakePersonNode, "Parent");
            var first = new GroupByPropertyNode("Parent", parent, null);
            properties.Add(first);
            var stacks = new Stack<SingleValueNode>[256];
            for (int i = 0; i < stacks.Length; i++)
            {
                stacks[i] = new Stack<SingleValueNode>();
                stacks[i].Push(new SingleValueOpenPropertyAccessNode(parent, "Child"));
                stacks[i].Push(parent);
            }

            MethodInfo method = typeof(ApplyBinder).GetMethod("RegisterProperty", BindingFlags.Static | BindingFlags.NonPublic);
            Action<IList<GroupByPropertyNode>, Stack<SingleValueNode>> register;
            if (method.GetParameters().Length == 2)
            {
                register = method.CreateDelegate<Action<IList<GroupByPropertyNode>, Stack<SingleValueNode>>>();
            }
            else
            {
                Assert.Equal(3, method.GetParameters().Length);
                var indexed = method.CreateDelegate<Action<IList<GroupByPropertyNode>, Stack<SingleValueNode>, Dictionary<IList<GroupByPropertyNode>, Dictionary<string, GroupByPropertyNode>>>>();
                var indexes = new Dictionary<IList<GroupByPropertyNode>, Dictionary<string, GroupByPropertyNode>>(ReferenceEqualityComparer.Instance);
                register = (siblings, stack) => indexed(siblings, stack, indexes);
            }

            foreach (Stack<SingleValueNode> stack in stacks)
            {
                register(properties, stack);
            }

            int reads = properties.Reads;
            Assert.Equal(257, properties.Count);
            Assert.Same(first, properties[256]);
            Assert.Equal(256, first.ChildTransformations.Count);
            Assert.All(first.ChildTransformations, child => Assert.Equal("Child", child.Name));
            Assert.True(reads <= 4 * (257 + 256 + 512), $"Read {reads} sibling entries.");
        }

        [Theory]
        [InlineData("groupby((MyAddress,MyAddress/City,MyAddress,MyAddress/City))", true)]
        [InlineData("groupby((MyAddress/City,MyAddress,MyAddress/City,MyAddress))", false)]
        public void GroupByPreservesDuplicateLeavesAndFirstMatchingContainer(string query, bool leafFirst)
        {
            var parser = new ODataQueryOptionParser(HardCodedTestModel.TestModel, HardCodedTestModel.GetPersonType(), HardCodedTestModel.GetPeopleSet(), new Dictionary<string, string> { { "$apply", query } });
            GroupByTransformationNode group = Assert.IsType<GroupByTransformationNode>(Assert.Single(parser.ParseApply().Transformations));
            GroupByPropertyNode[] roots = group.GroupingProperties.ToArray();
            Assert.Equal(leafFirst ? 2 : 3, roots.Length);
            Assert.All(roots, root => Assert.Equal("MyAddress", root.Name));
            Assert.Equal(leafFirst, roots[0].Expression != null);
            Assert.Equal(new[] { "City", "City" }, roots[0].ChildTransformations.Select(child => child.Name));
            Assert.All(roots.Skip(1), root => Assert.Empty(root.ChildTransformations));
        }

        [Fact]
        public void GroupByKeepsRepeatedIntermediateNamesScopedToTheirParents()
        {
            string query = "groupby((MyAddress/NextHome/City,MyFavoritePainting/ArtistAddress/NextHome/City,MyAddress/NextHome/City))";
            var parser = new ODataQueryOptionParser(HardCodedTestModel.TestModel, HardCodedTestModel.GetPersonType(), HardCodedTestModel.GetPeopleSet(), new Dictionary<string, string> { { "$apply", query } });
            GroupByTransformationNode group = Assert.IsType<GroupByTransformationNode>(Assert.Single(parser.ParseApply().Transformations));
            GroupByPropertyNode[] roots = group.GroupingProperties.ToArray();
            Assert.Equal(new[] { "MyAddress", "MyFavoritePainting" }, roots.Select(root => root.Name));
            GroupByPropertyNode firstHome = Assert.Single(roots[0].ChildTransformations);
            GroupByPropertyNode artistAddress = Assert.Single(roots[1].ChildTransformations);
            Assert.Equal("ArtistAddress", artistAddress.Name);
            GroupByPropertyNode secondHome = Assert.Single(artistAddress.ChildTransformations);
            Assert.Equal("NextHome", firstHome.Name);
            Assert.Equal("NextHome", secondHome.Name);
            Assert.NotSame(firstHome, secondHome);
            Assert.Equal(new[] { "City", "City" }, firstHome.ChildTransformations.Select(child => child.Name));
            Assert.Equal("City", Assert.Single(secondHome.ChildTransformations).Name);
            Assert.All(firstHome.ChildTransformations.Concat(secondHome.ChildTransformations), child => Assert.Empty(child.ChildTransformations));
        }

        [Fact]
        public void EmptyApplyAndGroupByRetainExpectedBindingState()
        {
            int calls = 0;
            var metadata = new MetadataBinder(_bindingState);
            var binder = new ApplyBinder(token => { calls++; return metadata.Bind(token); }, _bindingState);
            var previousNames = _bindingState.AggregatedPropertyNames;
            bool collapsed = _bindingState.IsCollapsed;
            Assert.Empty(binder.BindApply(Array.Empty<QueryToken>()).Transformations);
            Assert.Same(previousNames, _bindingState.AggregatedPropertyNames);
            Assert.Equal(collapsed, _bindingState.IsCollapsed);
            var input = new GroupByToken(Array.Empty<EndPathToken>(), null);
            var group = Assert.IsType<GroupByTransformationNode>(Assert.Single(binder.BindApply(new[] { input }).Transformations));
            Assert.Empty(group.GroupingProperties);
            Assert.Null(group.ChildTransformations);
            Assert.True(_bindingState.IsCollapsed);
            Assert.Empty(_bindingState.AggregatedPropertyNames);
            Assert.Equal(0, calls);
        }

        [Fact]
        public void GroupByBindingFailureDoesNotPublishStateAndAllowsFreshRetry()
        {
            var failure = new InvalidOperationException("Property binding stopped.");
            var metadata = new MetadataBinder(_bindingState);
            bool fail = true;
            int calls = 0;
            var binder = new ApplyBinder(token =>
            {
                calls++;
                if (fail && token is EndPathToken path && path.Identifier == "Name")
                {
                    throw failure;
                }

                return metadata.Bind(token);
            }, _bindingState);
            var previousNames = _bindingState.AggregatedPropertyNames;
            bool collapsed = _bindingState.IsCollapsed;
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => binder.BindApply(_parser.ParseApply("groupby((MyAddress/City,Name))"))));
            Assert.Equal(2, calls);
            Assert.Same(previousNames, _bindingState.AggregatedPropertyNames);
            Assert.Equal(collapsed, _bindingState.IsCollapsed);
            fail = false;
            var group = Assert.IsType<GroupByTransformationNode>(Assert.Single(binder.BindApply(_parser.ParseApply("groupby((MyAddress/City))")).Transformations));
            GroupByPropertyNode address = Assert.Single(group.GroupingProperties);
            Assert.Equal("MyAddress", address.Name);
            Assert.Equal("City", Assert.Single(address.ChildTransformations).Name);
            Assert.True(_bindingState.IsCollapsed);
            Assert.Equal(3, calls);
        }

        [Fact]
        public void UnsupportedGroupByChildDoesNotPublishState()
        {
            var metadata = new MetadataBinder(_bindingState);
            var binder = new ApplyBinder(metadata.Bind, _bindingState);
            var previousNames = _bindingState.AggregatedPropertyNames;
            bool collapsed = _bindingState.IsCollapsed;
            var properties = new[] { new EndPathToken("Name", null) };
            var unsupported = new GroupByToken(properties, new ComputeToken(Array.Empty<ComputeExpressionToken>()));
            Assert.Throws<ODataException>(() => binder.BindApply(new[] { unsupported }));
            Assert.Same(previousNames, _bindingState.AggregatedPropertyNames);
            Assert.Equal(collapsed, _bindingState.IsCollapsed);
            var supported = new GroupByToken(properties, null);
            var group = Assert.IsType<GroupByTransformationNode>(Assert.Single(binder.BindApply(new[] { supported }).Transformations));
            Assert.Equal("Name", Assert.Single(group.GroupingProperties).Name);
        }

        [Fact]
        public void GroupByIndexesRetainOrdinalSiblingNames()
        {
            var model = new EdmModel();
            var place = new EdmComplexType("Ordinal", "Place");
            place.AddStructuralProperty("Name", EdmPrimitiveTypeKind.String);
            var row = new EdmEntityType("Ordinal", "Row");
            row.AddKeys(row.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32, false));
            row.AddStructuralProperty("Place", new EdmComplexTypeReference(place, false));
            row.AddStructuralProperty("place", new EdmComplexTypeReference(place, false));
            var container = new EdmEntityContainer("Ordinal", "Container");
            var rows = container.AddEntitySet("Rows", row);
            model.AddElement(place);
            model.AddElement(row);
            model.AddElement(container);
            var parser = new ODataQueryOptionParser(model, row, rows, new Dictionary<string, string> { { "$apply", "groupby((Place/Name,place/Name,Place/Name))" } });
            var group = Assert.IsType<GroupByTransformationNode>(Assert.Single(parser.ParseApply().Transformations));
            GroupByPropertyNode[] roots = group.GroupingProperties.ToArray();
            Assert.Equal(new[] { "Place", "place" }, roots.Select(property => property.Name));
            Assert.NotSame(roots[0], roots[1]);
            Assert.Equal(new[] { "Name", "Name" }, roots[0].ChildTransformations.Select(property => property.Name));
            Assert.Equal("Name", Assert.Single(roots[1].ChildTransformations).Name);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(16)]
        [InlineData(32)]
        [InlineData(64)]
        public void GroupByRetainsDeepComplexPaths(int depth)
        {
            string path = "MyAddress/" + string.Concat(Enumerable.Repeat("NextHome/", depth)) + "City";
            var parser = new ODataQueryOptionParser(HardCodedTestModel.TestModel, HardCodedTestModel.GetPersonType(), HardCodedTestModel.GetPeopleSet(), new Dictionary<string, string> { { "$apply", "groupby((" + path + "))" } });
            var group = Assert.IsType<GroupByTransformationNode>(Assert.Single(parser.ParseApply().Transformations));
            GroupByPropertyNode current = Assert.Single(group.GroupingProperties);
            Assert.Equal("MyAddress", current.Name);
            for (int level = 0; level < depth; level++)
            {
                current = Assert.Single(current.ChildTransformations);
                Assert.Equal("NextHome", current.Name);
                Assert.Null(current.Expression);
            }

            GroupByPropertyNode leaf = Assert.Single(current.ChildTransformations);
            Assert.Equal("City", leaf.Name);
            Assert.IsType<SingleValuePropertyAccessNode>(leaf.Expression);
            Assert.Empty(leaf.ChildTransformations);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(1024)]
        [InlineData(4096)]
        public void GroupByRetainsWideDuplicateLeaves(int count)
        {
            string query = "groupby((" + string.Join(",", Enumerable.Repeat("MyAddress/City", count)) + "))";
            var parser = new ODataQueryOptionParser(HardCodedTestModel.TestModel, HardCodedTestModel.GetPersonType(), HardCodedTestModel.GetPeopleSet(), new Dictionary<string, string> { { "$apply", query } });
            var group = Assert.IsType<GroupByTransformationNode>(Assert.Single(parser.ParseApply().Transformations));
            GroupByPropertyNode root = Assert.Single(group.GroupingProperties);
            Assert.Equal("MyAddress", root.Name);
            Assert.Equal(count, root.ChildTransformations.Count);
            Assert.All(root.ChildTransformations, leaf =>
            {
                Assert.Equal("City", leaf.Name);
                Assert.IsType<SingleValuePropertyAccessNode>(leaf.Expression);
                Assert.Empty(leaf.ChildTransformations);
            });
            if (count > 1)
            {
                Assert.NotSame(root.ChildTransformations[0], root.ChildTransformations[count - 1]);
            }
        }

        [Fact]
        public void AggregateAliasesEnumerateSourceOnce()
        {
            var source = new CountingList<AggregateExpressionBase>();
            IEdmTypeReference type = EdmCoreModel.Instance.GetInt32(false);
            for (int i = 0; i < 256; i++)
            {
                source.Add(new AggregateExpression(new ConstantNode(i), AggregationMethod.Sum, "Alias" + i, type));
            }

            var binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            typeof(ApplyBinder).GetField("aggregateExpressionsCache", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(binder, source);
            var lookup = typeof(ApplyBinder).GetMethod("GetTypeReferenceByPropertyName", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate<Func<string, IEdmTypeReference>>(binder);
            for (int i = 0; i < 256; i++)
            {
                Assert.Same(type, lookup("Alias255"));
            }

            Assert.Equal(1, source.Enumerations);
            Assert.Equal(256, source.Reads);
        }

        [Fact]
        public void AggregateAliasIndexPreservesFirstTypeIncludingNull()
        {
            IEdmTypeReference first = EdmCoreModel.Instance.GetInt32(false);
            IEdmTypeReference second = EdmCoreModel.Instance.GetDouble(true);
            var source = new AggregateExpressionBase[]
            {
                new AggregateCollectionExpression(FakeBindMethods.FakeCollectionPropertyAccessNode, AggregationMethodDefinition.Sum, "Value", second),
                new EntitySetAggregateExpression(new CollectionNavigationNode(FakeBindMethods.FakePersonNode, HardCodedTestModel.GetPersonMyPaintingsNavProp(), new EdmPathExpression("MyPaintings")), new[] { new AggregateExpression(new ConstantNode(1), AggregationMethod.Sum, "Nested", second) }),
                new AggregateExpression(new ConstantNode(1), AggregationMethod.Sum, "Value", first),
                new AggregateExpression(new ConstantNode(1), AggregationMethod.Sum, "Value", second),
                new AggregateExpression(new ConstantNode(1), AggregationMethod.Sum, "Null", null),
                new AggregateExpression(new ConstantNode(1), AggregationMethod.Sum, "Null", second),
                new AggregateExpression(new ConstantNode(1), AggregationMethod.Sum, "value", second),
                new AggregateExpression(new ConstantNode(1), AggregationMethod.Sum, "", second)
            };
            var binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            typeof(ApplyBinder).GetField("aggregateExpressionsCache", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(binder, source);
            var lookup = typeof(ApplyBinder).GetMethod("GetTypeReferenceByPropertyName", BindingFlags.Instance | BindingFlags.NonPublic).CreateDelegate<Func<string, IEdmTypeReference>>(binder);
            Assert.Same(first, lookup("Value"));
            Assert.Same(second, lookup("value"));
            Assert.Null(lookup("Null"));
            Assert.Null(lookup("missing"));
            Assert.Null(lookup(null));
            Assert.Null(lookup("MyPaintings"));
            Assert.Null(lookup("Nested"));
            Assert.Same(second, lookup(""));
        }

        [Theory]
        [InlineData("aggregate(ID with sum as Value)/aggregate(Value with average as Value)/aggregate(Value with sum as Final)")]
        [InlineData("groupby((Name),aggregate(ID with sum as Value))/groupby((Name),aggregate(Value with average as Value))/aggregate(Value with sum as Final)")]
        [InlineData("aggregate(ID with sum as Value)/filter(Value gt 0)/compute(Value as Value)/aggregate(Value with average as Value)/aggregate(Value with sum as Final)")]
        [InlineData("aggregate(ID with sum as Value)/groupby((Value))/aggregate(Value with average as Value)/aggregate(Value with sum as Final)")]
        public void AggregateAliasReplacementRetainsTypesAcrossTransformations(string query)
        {
            var parser = new ODataQueryOptionParser(HardCodedTestModel.TestModel, HardCodedTestModel.GetPersonType(), HardCodedTestModel.GetPeopleSet(), new Dictionary<string, string> { { "$apply", query } });
            ApplyClause apply = parser.ParseApply();
            var final = Assert.IsType<AggregateTransformationNode>(apply.Transformations.Last());
            AggregateExpression expression = Assert.IsType<AggregateExpression>(Assert.Single(final.AggregateExpressions));
            Assert.Equal("Final", expression.Alias);
            Assert.Equal(EdmPrimitiveTypeKind.Double, expression.TypeReference.PrimitiveKind());
        }

        private sealed class CountingList<T> : IList<T>
        {
            private readonly List<T> values = new List<T>();
            public int Reads { get; private set; }
            public int Enumerations { get; private set; }
            public bool RejectRepeatedEnumeration { get; set; }
            public int Count => values.Count;
            public bool IsReadOnly => false;
            public T this[int index] { get { Reads++; return values[index]; } set { values[index] = value; } }
            public IEnumerator<T> GetEnumerator()
            {
                Enumerations++;
                if (RejectRepeatedEnumeration && Enumerations > 1)
                {
                    throw new InvalidOperationException("The source was enumerated more than once.");
                }

                foreach (T value in values)
                {
                    Reads++;
                    yield return value;
                }
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            public void Add(T item) => values.Add(item);
            public void Clear() => values.Clear();
            public bool Contains(T item) => values.Contains(item);
            public void CopyTo(T[] array, int index) { foreach (T value in this) { array[index++] = value; } }
            public int IndexOf(T item) => values.IndexOf(item);
            public void Insert(int index, T item) => values.Insert(index, item);
            public bool Remove(T item) => values.Remove(item);
            public void RemoveAt(int index) => values.RemoveAt(index);
        }

        UriQueryExpressionParser _parser = new UriQueryExpressionParser(50);

        private static readonly ODataUriParserConfiguration _configuration =
            new ODataUriParserConfiguration(HardCodedTestModel.TestModel);
        private BindingState _bindingState = new BindingState(_configuration);

        public ApplyBinderTests()
        {
            ResourceRangeVariable implicitRangeVariable = new ResourceRangeVariable(ExpressionConstants.It,
                HardCodedTestModel.GetPersonTypeReference(), HardCodedTestModel.GetPeopleSet());
            this._bindingState = new BindingState(_configuration) { ImplicitRangeVariable = implicitRangeVariable };
            this._bindingState.RangeVariables.Push(
                new BindingState(_configuration) { ImplicitRangeVariable = implicitRangeVariable }.ImplicitRangeVariable);
        }

        [Fact]
        public void BindApplyWithNullShouldThrow()
        {
            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            Action bind = () => binder.BindApply(null);
            Assert.Throws<ArgumentNullException>("tokens", bind);
        }

        [Fact]
        public void BindApplyWithAggregateOnCollectionPropertyShouldReturnApplyClause()
        {
            string customFunctionName = "NS.UnionDateApplyBinder";
            try
            {
                var argument = EdmCoreModel.GetCollection(EdmCoreModel.Instance.GetDate(/*isNullable*/false));
                var existingCustomFunctionSignature = new FunctionSignatureWithReturnType(argument, argument);
                CustomUriFunctions.AddCustomUriFunction(customFunctionName, existingCustomFunctionSignature);

                IEnumerable<QueryToken> tokens = _parser.ParseApply($"aggregate(MyDates with {customFunctionName} as UnionDate)");

                ApplyBinder binder = new ApplyBinder(q => FakeBindMethods.FakeCollectionPropertyAccessNode, _bindingState);
                ApplyClause actual = binder.BindApply(tokens);

                Assert.NotNull(actual);
                AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(Assert.Single(actual.Transformations));

                Assert.Equal(TransformationNodeKind.Aggregate, aggregate.Kind);
                Assert.NotNull(aggregate.AggregateExpressions);

                AggregateCollectionExpression statement = Assert.IsType<AggregateCollectionExpression>(Assert.Single(aggregate.AggregateExpressions));
                Assert.Same(statement.Expression, FakeBindMethods.FakeCollectionPropertyAccessNode);

                Assert.Equal(AggregationMethod.Custom, statement.Method);
                Assert.Equal(customFunctionName, statement.MethodDefinition.MethodLabel);
                Assert.Equal("Collection(Edm.Date)", statement.TypeReference.FullName());
                Assert.Equal("UnionDate", statement.Alias);
            }
            finally
            {
                CustomUriFunctions.RemoveCustomUriFunction(customFunctionName);
            }
        }

        [Fact]
        public void BindApplyWithAggregateShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("aggregate(UnitPrice with sum as TotalPrice)");

            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.Aggregate, aggregate.Kind);
            Assert.NotNull(aggregate.AggregateExpressions);

            AggregateExpression statement = Assert.IsType<AggregateExpression>(Assert.Single(aggregate.AggregateExpressions));
            VerifyIsFakeSingleValueNode(statement.Expression);
            Assert.Equal(AggregationMethod.Sum, statement.Method);
            Assert.Equal("TotalPrice", statement.Alias);
        }

        [Fact]
        public void BindApplyWithAverageInAggregateShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("aggregate(UnitPrice with average as AveragePrice)");

            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindMethodReturningASingleFloatPrimitive, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.Aggregate, aggregate.Kind);
            Assert.NotNull(aggregate.AggregateExpressions);

            AggregateExpression statement = Assert.IsType<AggregateExpression>(Assert.Single(aggregate.AggregateExpressions));
            Assert.NotNull(statement.Expression);
            Assert.Same(FakeBindMethods.FakeSingleFloatPrimitive, statement.Expression);
            Assert.Equal(AggregationMethod.Average, statement.Method);
            Assert.Equal("AveragePrice", statement.Alias);
        }

        [Fact]
        public void BindApplyWithCountInAggregateShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("aggregate($count as TotalCount)");

            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.Aggregate, aggregate.Kind);
            Assert.NotNull(aggregate.AggregateExpressions);
            AggregateExpressionBase statementBase = Assert.Single(aggregate.AggregateExpressions);
            AggregateExpression statement = Assert.IsType<AggregateExpression>(statementBase);

            Assert.Equal(AggregationMethod.VirtualPropertyCount, statement.Method);
            Assert.Equal("TotalCount", statement.Alias);
        }

        [Fact]
        public void BindApplyWithAggregateAndFilterShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("aggregate(StockQuantity with sum as TotalPrice)/filter(TotalPrice eq 100)");
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);
            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            Assert.Equal(2, actual.Transformations.Count());

            List<TransformationNode> transformations = actual.Transformations.ToList();
            Assert.NotNull(transformations[1]);
            FilterTransformationNode filter = Assert.IsType<FilterTransformationNode>(transformations[1]);

            Assert.Equal(TransformationNodeKind.Filter, filter.Kind);

            FilterClause filterClause = filter.FilterClause;
            Assert.NotNull(filterClause.Expression);
            BinaryOperatorNode binaryOperation = Assert.IsType<BinaryOperatorNode>(filterClause.Expression);

            Assert.NotNull(binaryOperation.Left);
            ConvertNode propertyConvertNode = Assert.IsType<ConvertNode>(binaryOperation.Left);
            Assert.NotNull(propertyConvertNode.Source);
            SingleValueOpenPropertyAccessNode propertyAccess = Assert.IsType<SingleValueOpenPropertyAccessNode>(propertyConvertNode.Source);
            Assert.Equal("TotalPrice", propertyAccess.Name);
        }

        [Fact]
        public void BindApplyWitGroupByShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((UnitPrice, SalePrice))");

            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.NotNull(groupBy.GroupingProperties);
            Assert.Equal(2, groupBy.GroupingProperties.Count());

            List<GroupByPropertyNode> groupingProperties = groupBy.GroupingProperties.ToList();
            VerifyIsFakeSingleValueNode(groupingProperties[0].Expression);
            VerifyIsFakeSingleValueNode(groupingProperties[1].Expression);

            Assert.Null(groupBy.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithNavigationShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyDog/City))");

            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindMethodReturnsPersonDogColorNavigation, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.NotNull(groupBy.GroupingProperties);
            Assert.Null(groupBy.ChildTransformations);

            GroupByPropertyNode dogNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Null(dogNode.Expression);
            Assert.Equal("MyDog", dogNode.Name);
            Assert.NotNull(dogNode.ChildTransformations);

            List<GroupByPropertyNode> groupingProperties = groupBy.GroupingProperties.ToList();
            Assert.Null(groupBy.ChildTransformations);

            GroupByPropertyNode colorNode = Assert.Single(dogNode.ChildTransformations);
            Assert.Equal("Color", colorNode.Name);
            Assert.Same(FakeBindMethods.FakePersonDogColorNode, colorNode.Expression);
            Assert.Empty(colorNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithComplexShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyAddress/City))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            TransformationNode transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);
            GroupByPropertyNode addressNode = Assert.Single(groupBy.GroupingProperties);

            Assert.Equal("MyAddress", addressNode.Name);
            Assert.Null(addressNode.Expression);

            GroupByPropertyNode cityNode = Assert.Single(addressNode.ChildTransformations);
            Assert.Equal("City", cityNode.Name);
            Assert.NotNull(cityNode.Expression);
            Assert.Empty(cityNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithOpenComplexShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyOpenAddress/City))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);


            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            TransformationNode transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);
            GroupByPropertyNode addressNode = Assert.Single(groupBy.GroupingProperties);

            Assert.Equal("MyOpenAddress", addressNode.Name);
            Assert.Null(addressNode.Expression);

            GroupByPropertyNode cityNode = Assert.Single(addressNode.ChildTransformations);
            Assert.Equal("City", cityNode.Name);
            Assert.NotNull(cityNode.Expression);
            Assert.Empty(cityNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithDeepNavigationShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyDog/FastestOwner/FirstName))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            TransformationNode transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.NotNull(groupBy.GroupingProperties);
            Assert.Null(groupBy.ChildTransformations);
            GroupByPropertyNode dogNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyDog", dogNode.Name);
            Assert.Null(dogNode.Expression);

            GroupByPropertyNode ownerNode = Assert.Single(dogNode.ChildTransformations);
            Assert.Equal("FastestOwner", ownerNode.Name);
            Assert.Null(ownerNode.Expression);

            GroupByPropertyNode nameNode = Assert.Single(ownerNode.ChildTransformations);
            Assert.Equal("FirstName", nameNode.Name);
            Assert.NotNull(nameNode.Expression);
            Assert.Empty(nameNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithDeepComplexShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyAddress/NextHome/City))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.NotNull(groupBy.GroupingProperties);
            Assert.Null(groupBy.ChildTransformations);

            GroupByPropertyNode addressNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyAddress", addressNode.Name);
            Assert.Null(addressNode.Expression);

            GroupByPropertyNode nextHomeNode = Assert.Single(addressNode.ChildTransformations);
            Assert.Equal("NextHome", nextHomeNode.Name);
            Assert.Null(nextHomeNode.Expression);

            GroupByPropertyNode cityNode = Assert.Single(nextHomeNode.ChildTransformations);
            Assert.Equal("City", cityNode.Name);
            Assert.NotNull(cityNode.Expression);
            Assert.Empty(cityNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithNavigationAndComplexShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyFavoritePainting/ArtistAddress/City))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);

            GroupByPropertyNode paintingNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyFavoritePainting", paintingNode.Name);
            Assert.Null(paintingNode.Expression);

            GroupByPropertyNode artistAddressNode = Assert.Single(paintingNode.ChildTransformations);
            Assert.Equal("ArtistAddress", artistAddressNode.Name);
            Assert.Null(artistAddressNode.Expression);

            GroupByPropertyNode cityNode = Assert.Single(artistAddressNode.ChildTransformations);
            Assert.Equal("City", cityNode.Name);
            Assert.NotNull(cityNode.Expression);
            Assert.Empty(cityNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithComplexAndNavigationShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyAddress/PostBoxPainting/Artist))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);

            GroupByPropertyNode addressNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyAddress", addressNode.Name);
            Assert.Null(addressNode.Expression);

            GroupByPropertyNode postBoxPaintingNode = Assert.Single(addressNode.ChildTransformations);
            Assert.Equal("PostBoxPainting", postBoxPaintingNode.Name);
            Assert.Null(postBoxPaintingNode.Expression);

            GroupByPropertyNode artistNode = Assert.Single(postBoxPaintingNode.ChildTransformations);
            Assert.Equal("Artist", artistNode.Name);
            Assert.NotNull(artistNode.Expression);
            Assert.Empty(artistNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithDeepNavigationAndComplexShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyDog/LionWhoAteMe/LionHeartbeat/Frequency))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);

            GroupByPropertyNode dogNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyDog", dogNode.Name);
            Assert.Null(dogNode.Expression);

            GroupByPropertyNode lionNode = Assert.Single(dogNode.ChildTransformations);
            Assert.Equal("LionWhoAteMe", lionNode.Name);
            Assert.Null(lionNode.Expression);

            GroupByPropertyNode heartBeatNode = Assert.Single(lionNode.ChildTransformations);
            Assert.Equal("LionHeartbeat", heartBeatNode.Name);
            Assert.Null(heartBeatNode.Expression);

            GroupByPropertyNode frequencyNode = Assert.Single(heartBeatNode.ChildTransformations);
            Assert.Equal("Frequency", frequencyNode.Name);
            Assert.NotNull(frequencyNode.Expression);
            Assert.Empty(frequencyNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithDeepComplexAndNavigationShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyAddress/NextHome/PostBoxPainting/Artist))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);

            GroupByPropertyNode addressNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyAddress", addressNode.Name);
            Assert.Null(addressNode.Expression);

            GroupByPropertyNode nextHomeNode = Assert.Single(addressNode.ChildTransformations);
            Assert.Equal("NextHome", nextHomeNode.Name);
            Assert.Null(nextHomeNode.Expression);

            GroupByPropertyNode postBoxPaintingNode = Assert.Single(nextHomeNode.ChildTransformations);
            Assert.Equal("PostBoxPainting", postBoxPaintingNode.Name);
            Assert.Null(postBoxPaintingNode.Expression);

            GroupByPropertyNode artistNode = Assert.Single(postBoxPaintingNode.ChildTransformations);
            Assert.Equal("Artist", artistNode.Name);
            Assert.NotNull(artistNode.Expression);
            Assert.Empty(artistNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithComplexAndDeepNavigationAndComplexShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyAddress/PostBoxPainting/Owner/MyAddress/City))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);

            GroupByPropertyNode addressNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyAddress", addressNode.Name);
            Assert.Null(addressNode.Expression);

            GroupByPropertyNode postBoxPaintingNode = Assert.Single(addressNode.ChildTransformations);
            Assert.Equal("PostBoxPainting", postBoxPaintingNode.Name);
            Assert.Null(postBoxPaintingNode.Expression);

            GroupByPropertyNode ownerNode = Assert.Single(postBoxPaintingNode.ChildTransformations);
            Assert.Equal("Owner", ownerNode.Name);
            Assert.Null(ownerNode.Expression);

            GroupByPropertyNode ownerAddressNode = Assert.Single(ownerNode.ChildTransformations);
            Assert.Equal("MyAddress", ownerAddressNode.Name);
            Assert.Null(ownerAddressNode.Expression);

            GroupByPropertyNode cityNode = Assert.Single(ownerAddressNode.ChildTransformations);
            Assert.Equal("City", cityNode.Name);
            Assert.NotNull(cityNode.Expression);
            Assert.Empty(cityNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithNavigationAndDeepComplexAndNavigationShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyFavoritePainting/ArtistAddress/NextHome/PostBoxPainting/Artist))");

            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);

            GroupByPropertyNode favoritePaintingNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyFavoritePainting", favoritePaintingNode.Name);
            Assert.Null(favoritePaintingNode.Expression);

            GroupByPropertyNode artistAddressNode = Assert.Single(favoritePaintingNode.ChildTransformations);
            Assert.Equal("ArtistAddress", artistAddressNode.Name);
            Assert.Null(artistAddressNode.Expression);

            GroupByPropertyNode nextHomeNode = Assert.Single(artistAddressNode.ChildTransformations);
            Assert.Equal("NextHome", nextHomeNode.Name);
            Assert.Null(nextHomeNode.Expression);

            GroupByPropertyNode postBoxPaintingNode = Assert.Single(nextHomeNode.ChildTransformations);
            Assert.Equal("PostBoxPainting", postBoxPaintingNode.Name);
            Assert.Null(postBoxPaintingNode.Expression);

            GroupByPropertyNode artistNode = Assert.Single(postBoxPaintingNode.ChildTransformations);
            Assert.Equal("Artist", artistNode.Name);
            Assert.NotNull(artistNode.Expression);
            Assert.Empty(artistNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitGroupByWithAggregateShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((UnitPrice, SalePrice), aggregate(UnitPrice with sum as TotalPrice))");

            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(Assert.Single(actual.Transformations));

            Assert.NotNull(groupBy.ChildTransformations);
        }

        [Fact]
        public void BindApplyWitFilterShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("filter(UnitPrice eq 5)");

            ApplyBinder binder = new ApplyBinder(BindMethodReturnsBooleanPrimitive, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);
            actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            FilterTransformationNode filter = Assert.IsType<FilterTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.Filter, filter.Kind);
            Assert.NotNull(filter.FilterClause.Expression);
            Assert.Same(_booleanPrimitiveNode, filter.FilterClause.Expression);
        }

        [Fact]
        public void BindApplyWitComputeShouldReturnApplyClause()
        {
            var tokens = _parser.ParseApply("compute(UnitPrice mul 5 as BigPrice)");

            var binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            var actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            ComputeTransformationNode compute = Assert.IsType<ComputeTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.Compute, compute.Kind);
            Assert.NotNull(compute.Expressions);
            ComputeExpression statement = Assert.Single(compute.Expressions);
            VerifyIsFakeSingleValueNode(statement.Expression);
            Assert.Equal("BigPrice", statement.Alias);
        }

        [Fact]
        public void BindApplyWithComputeAfterGroupByShouldReturnApplyClause()
        {
            var tokens = _parser.ParseApply("groupby((ID, SSN), aggregate(LifeTime with sum as TotalLife))/compute(TotalLife as TotalLife2)");

            BindingState state = new BindingState(_configuration);
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            var actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            Assert.Equal(2, actual.Transformations.Count());

            ComputeTransformationNode compute = Assert.IsType<ComputeTransformationNode>(actual.Transformations.Last());
            Assert.Equal(TransformationNodeKind.Compute, compute.Kind);
            ComputeExpression statement = Assert.Single(compute.Expressions);
            Assert.Equal("TotalLife2", statement.Alias);
        }

        [Fact]
        public void BindApplyWithMultipleGroupBysShouldReturnApplyClause()
        {
            var tokens = _parser.ParseApply("groupby((MyDog/Color, MyDog/Breed))/groupby((MyDog/Color), aggregate(MyDog/Breed with max as MaxBreed))");

            BindingState state = new BindingState(_configuration);
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            var actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            Assert.Equal(2, actual.Transformations.Count());

            Assert.IsType<GroupByTransformationNode>(actual.Transformations.Last());
        }

        [Fact]
        public void BindApplyWitMultipleTokensShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens =
                _parser.ParseApply(
                    "groupby((ID, SSN, LifeTime))/aggregate(LifeTime with sum as TotalLife)/groupby((TotalLife))/aggregate(TotalLife with sum as TotalTotalLife)");

            BindingState state = new BindingState(_configuration);
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            Assert.Equal(4, actual.Transformations.Count());

            List<TransformationNode> transformations = actual.Transformations.ToList();

            Assert.NotNull(transformations[0]);
            Assert.IsType<GroupByTransformationNode>(transformations[0]);

            Assert.NotNull(transformations[1]);
            Assert.IsType<AggregateTransformationNode>(transformations[1]);

            Assert.NotNull(transformations[2]);
            Assert.IsType<GroupByTransformationNode>(transformations[2]);

            Assert.NotNull(transformations[3]);
            Assert.IsType<AggregateTransformationNode>(transformations[3]);
        }

        [Fact]
        public void BindApplyWithComputeShouldReturnApplyClause()
        {
            var tokens = _parser.ParseApply("compute(UnitPrice mul 5 as BigPrice)");

            var binder = new ApplyBinder(FakeBindMethods.BindSingleComplexProperty, _bindingState);
            var actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            ComputeTransformationNode compute = Assert.IsType<ComputeTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.Compute, compute.Kind);
            Assert.NotNull(compute.Expressions);
            ComputeExpression statement = Assert.Single(compute.Expressions);
            VerifyIsFakeSingleValueNode(statement.Expression);
            Assert.Equal("BigPrice", statement.Alias);
        }

        [Fact]
        public void BindApplyWithEntitySetAggregationReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens =
                _parser.ParseApply(
                    "groupby((LifeTime),aggregate(MyPaintings($count as Count)))");

            BindingState state = new BindingState(_configuration);
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            Assert.NotNull(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(Assert.Single(actual.Transformations));

            Assert.NotNull(groupBy.GroupingProperties);

            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(groupBy.ChildTransformations);
            Assert.NotNull(aggregate.AggregateExpressions);

            Assert.IsType<EntitySetAggregateExpression>(Assert.Single(aggregate.AggregateExpressions));
        }

        [Fact]
        public void BindApplyWithEntitySetAggregationWithoutGroupByReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens =
                _parser.ParseApply(
                    "aggregate(MyPaintings(Value with sum as TotalValue))");

            BindingState state = new BindingState(_configuration);
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            Assert.NotNull(actual.Transformations);
            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(Assert.Single(actual.Transformations));
            Assert.NotNull(aggregate.AggregateExpressions);
            Assert.IsType<EntitySetAggregateExpression>(Assert.Single(aggregate.AggregateExpressions));
        }

        private readonly ODataUriParserConfiguration V4configuration = new ODataUriParserConfiguration(HardCodedTestModel.TestModel);

        [Fact]
        public void BindApplyWithExpandReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens =
                _parser.ParseApply(
                    "expand(MyPaintings, filter(FrameColor eq 'Red'))/groupby((LifeTime),aggregate(MyPaintings($count as Count)))");

            BindingState state = new BindingState(_configuration);
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState, V4configuration, new ODataPathInfo(HardCodedTestModel.GetPersonType(), HardCodedTestModel.GetPeopleSet()));
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            Assert.Equal(2, actual.Transformations.Count());

            ExpandTransformationNode expand = Assert.IsType<ExpandTransformationNode>(actual.Transformations.First());

            Assert.NotNull(expand.ExpandClause);
            ExpandedNavigationSelectItem expandItem = Assert.IsType<ExpandedNavigationSelectItem>(Assert.Single(expand.ExpandClause.SelectedItems));

            Assert.Equal("Paintings", expandItem.NavigationSource.Name);
            Assert.NotNull(expandItem.FilterOption);

            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(actual.Transformations.Last());
            Assert.Single(groupBy.GroupingProperties);

            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(groupBy.ChildTransformations);
            Assert.IsType<EntitySetAggregateExpression>(Assert.Single(aggregate.AggregateExpressions));
        }

        [Fact]
        public void BindApplyWithNestedExpandReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens =
                _parser.ParseApply(
                    "expand(MyPaintings, filter(FrameColor eq 'Red'), expand(Owner, filter(Name eq 'Me')))");

            BindingState state = new BindingState(_configuration);
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState, V4configuration, new ODataPathInfo(HardCodedTestModel.GetPersonType(), HardCodedTestModel.GetPeopleSet()));
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            ExpandTransformationNode expand = Assert.IsType<ExpandTransformationNode>(Assert.Single(actual.Transformations));

            Assert.NotNull(expand.ExpandClause);
            ExpandedNavigationSelectItem expandItem = Assert.IsType<ExpandedNavigationSelectItem>(Assert.Single(expand.ExpandClause.SelectedItems));

            Assert.Equal("Paintings", expandItem.NavigationSource.Name);
            Assert.NotNull(expandItem.SelectAndExpand);
            Assert.NotNull(expandItem.FilterOption);

            ExpandedNavigationSelectItem expandItem1 = Assert.IsType<ExpandedNavigationSelectItem>(Assert.Single(expandItem.SelectAndExpand.SelectedItems));
            Assert.NotNull(expandItem1.FilterOption);
        }

        [Fact]
        public void BindVirtualPropertiesAfterCollapseReturnsApplyClause()
        {
            IEnumerable<QueryToken> tokens =
                _parser.ParseApply(
                    "groupby((ID))/aggregate($count as Count)");

            BindingState state = new BindingState(_configuration);
            MetadataBinder metadataBinder = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBinder.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            Assert.Equal(2, actual.Transformations.Count());
            Assert.IsType<GroupByTransformationNode>(actual.Transformations.First());
            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(actual.Transformations.Last());
            AggregateExpression aggExp = Assert.IsType<AggregateExpression>(Assert.Single(aggregate.AggregateExpressions));
            Assert.Equal(AggregationMethod.VirtualPropertyCount, aggExp.Method);
        }

        [Fact]
        public void BindApplyWithGroupByAndTypeCastShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((Fully.Qualified.Namespace.Employee/WorkEmail))");

            MetadataBinder metadataBiner = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBiner.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);

            GroupByPropertyNode workEmailNode = Assert.Single(groupBy.GroupingProperties);
            Assert.NotNull(workEmailNode.Expression);
            Assert.Empty(workEmailNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWithGroupByComplexAndTypeCastShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("groupby((MyAddress/Fully.Qualified.Namespace.HomeAddress/HomeNO))");

            MetadataBinder metadataBiner = new MetadataBinder(_bindingState);

            ApplyBinder binder = new ApplyBinder(metadataBiner.Bind, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);

            var transformation = Assert.Single(actual.Transformations);
            GroupByTransformationNode groupBy = Assert.IsType<GroupByTransformationNode>(transformation);

            Assert.Equal(TransformationNodeKind.GroupBy, groupBy.Kind);
            Assert.Null(groupBy.ChildTransformations);
            Assert.NotNull(groupBy.GroupingProperties);

            GroupByPropertyNode addressNode = Assert.Single(groupBy.GroupingProperties);
            Assert.Equal("MyAddress", addressNode.Name);
            Assert.Null(addressNode.Expression);

            GroupByPropertyNode homeNode = Assert.Single(addressNode.ChildTransformations);
            Assert.NotNull(homeNode.Expression);
            Assert.Empty(homeNode.ChildTransformations);
        }

        [Fact]
        public void BindApplyWithAverageWithUInt16PropertyShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("aggregate(FavoriteNumber with average as AverageFavoriteNumber)");

            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindMethodReturningASingleFloatPrimitive, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.Aggregate, aggregate.Kind);
            Assert.NotNull(aggregate.AggregateExpressions);

            AggregateExpression statement = Assert.IsType<AggregateExpression>(Assert.Single(aggregate.AggregateExpressions));
            Assert.NotNull(statement.Expression);
            Assert.Same(FakeBindMethods.FakeSingleFloatPrimitive, statement.Expression);
            Assert.Equal(AggregationMethod.Average, statement.Method);
            Assert.Equal("AverageFavoriteNumber", statement.Alias);
        }

        [Fact]
        public void BindApplyWithAverageWithInt16PropertyShouldReturnApplyClause()
        {
            IEnumerable<QueryToken> tokens = _parser.ParseApply("aggregate(SecondFavoriteNumber with average as AverageFavoriteNumber)");

            ApplyBinder binder = new ApplyBinder(FakeBindMethods.BindMethodReturningASingleFloatPrimitive, _bindingState);
            ApplyClause actual = binder.BindApply(tokens);

            Assert.NotNull(actual);
            AggregateTransformationNode aggregate = Assert.IsType<AggregateTransformationNode>(Assert.Single(actual.Transformations));

            Assert.Equal(TransformationNodeKind.Aggregate, aggregate.Kind);
            Assert.NotNull(aggregate.AggregateExpressions);

            AggregateExpression statement = Assert.IsType<AggregateExpression>(Assert.Single(aggregate.AggregateExpressions));
            Assert.NotNull(statement.Expression);
            Assert.Same(FakeBindMethods.FakeSingleFloatPrimitive, statement.Expression);
            Assert.Equal(AggregationMethod.Average, statement.Method);
            Assert.Equal("AverageFavoriteNumber", statement.Alias);
        }

        private static ConstantNode _booleanPrimitiveNode = new ConstantNode(true);

        private static SingleValueNode BindMethodReturnsBooleanPrimitive(QueryToken token)
        {
            return _booleanPrimitiveNode;
        }

        private static void VerifyIsFakeSingleValueNode(QueryNode node)
        {
            Assert.NotNull(node);
            Assert.Same(FakeBindMethods.FakeSingleComplexProperty, node);
        }
    }
}
