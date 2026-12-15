//---------------------------------------------------------------------
// <copyright file="SelectBinderTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Xunit;

namespace Microsoft.OData.Tests.UriParser.Binders
{
    /// <summary>
    /// Test cases related $expand and $select.
    /// </summary>
    public class SelectExpandBinderTests
    {
        private delegate void AddSelection(SelectItem item, List<SelectItem> items, ref WildcardSelectItem firstWildcard);

        [Fact]
        public void FirstWildcardStablyCompactsLargeStructuralPrefix()
        {
            var structural = new PathSelectItem(new ODataSelectPath(new PropertySegment(HardCodedTestModel.GetPersonNameProp())));
            var retained = new NamespaceQualifiedWildcardSelectItem("Fully.Qualified.Namespace");
            var selected = new List<SelectItem>();
            for (int i = 0; i < 1024; i++)
            {
                selected.Add(structural);
                selected.Add(retained);
            }

            var add = (AddSelection)typeof(SelectExpandBinder).GetMethod("AddToSelectedItems", BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate(typeof(AddSelection));
            WildcardSelectItem first = null;
            var wildcard = new WildcardSelectItem();
            add(wildcard, selected, ref first);
            Assert.Same(wildcard, first);
            Assert.Equal(1025, selected.Count);
            Assert.All(selected.Take(1024), item => Assert.Same(retained, item));
            Assert.Same(wildcard, selected[1024]);
            Assert.Equal(1024, wildcard.SubsumedSelectItems.Count());
            Assert.All(wildcard.SubsumedSelectItems, item => Assert.Same(structural, item));
        }

#if NETCOREAPP3_1_OR_GREATER
        [Fact]
        public void RepeatedWildcardsAvoidRepeatedFilteringAllocations()
        {
            MethodInfo method = typeof(SelectExpandBinder).GetMethod("AddToSelectedItems", BindingFlags.Static | BindingFlags.NonPublic);
            AddSelection add;
            if (method.GetParameters().Length == 2)
            {
                var original = (Action<SelectItem, List<SelectItem>>)method.CreateDelegate(typeof(Action<SelectItem, List<SelectItem>>));
                add = (SelectItem item, List<SelectItem> items, ref WildcardSelectItem first) => original(item, items);
            }
            else
            {
                Assert.Equal(3, method.GetParameters().Length);
                add = (AddSelection)method.CreateDelegate(typeof(AddSelection));
            }

            var wildcardItems = Enumerable.Range(0, 1025).Select(_ => new WildcardSelectItem()).ToArray();
            var selected = new List<SelectItem>(wildcardItems.Length);
            WildcardSelectItem firstWildcard = null;
            add(wildcardItems[0], selected, ref firstWildcard);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 1; i < wildcardItems.Length; i++)
            {
                add(wildcardItems[i], selected, ref firstWildcard);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(wildcardItems, selected);
            Assert.All(wildcardItems, item => Assert.Empty(item.SubsumedSelectItems));
            Assert.True(allocated <= 4096, $"Allocated {allocated} bytes for repeated wildcard additions.");
        }
#endif

        [Fact]
        public void RepeatedWildcardsPreserveFirstSubsumedOwnership()
        {
            SelectExpandClause clause = BinderForPerson.Bind(null, ParseSelectToken("Name,*,Birthdate,*,MyDog,*"));
            WildcardSelectItem[] wildcards = clause.SelectedItems.OfType<WildcardSelectItem>().ToArray();
            Assert.False(clause.AllSelected);
            Assert.Equal(3, wildcards.Length);
            Assert.Equal(wildcards, clause.SelectedItems);
            Assert.Equal(new[] { "Name", "Birthdate", "MyDog" }, wildcards[0].SubsumedSelectItems.Cast<PathSelectItem>().Select(item => item.SelectedPath.LastSegment.Identifier));
            Assert.Empty(wildcards[1].SubsumedSelectItems);
            Assert.Empty(wildcards[2].SubsumedSelectItems);
        }

        [Fact]
        public void WildcardOwnershipRemainsLocalAcrossBindings()
        {
            SelectExpandClause firstClause = BinderForPerson.Bind(null, ParseSelectToken("Name,*"));
            WildcardSelectItem first = Assert.IsType<WildcardSelectItem>(Assert.Single(firstClause.SelectedItems));
            SelectExpandClause secondClause = BinderForPerson.Bind(null, ParseSelectToken("Birthdate,*"));
            WildcardSelectItem second = Assert.IsType<WildcardSelectItem>(Assert.Single(secondClause.SelectedItems));
            SelectExpandClause namedClause = BinderForPerson.Bind(null, ParseSelectToken("Name"));
            Assert.NotSame(first, second);
            Assert.Equal("Name", Assert.IsType<PathSelectItem>(Assert.Single(first.SubsumedSelectItems)).SelectedPath.LastSegment.Identifier);
            Assert.Equal("Birthdate", Assert.IsType<PathSelectItem>(Assert.Single(second.SubsumedSelectItems)).SelectedPath.LastSegment.Identifier);
            Assert.Equal("Name", Assert.IsType<PathSelectItem>(Assert.Single(namedClause.SelectedItems)).SelectedPath.LastSegment.Identifier);
            Assert.False(namedClause.AllSelected);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void BindEnumeratesEmptyAndOneShotSourcesOnce(int count)
        {
            var selections = new[] { new SelectTermToken(new NonSystemToken("Name", null, null)), new SelectTermToken(new NonSystemToken("Birthdate", null, null)) }.Take(count).ToArray();
            var expansions = new[] { new ExpandTermToken(new NonSystemToken("MyDog", null, null)), new ExpandTermToken(new NonSystemToken("MyFriendsDogs", null, null)) }.Take(count).ToArray();
            int selectEnumerations = 0;
            int expandEnumerations = 0;
            var selectSource = Enumerable.Range(0, 1).SelectMany(_ =>
            {
                Assert.Equal(1, ++selectEnumerations);
                return selections;
            });
            var expandSource = Enumerable.Range(0, 1).SelectMany(_ =>
            {
                Assert.Equal(1, ++expandEnumerations);
                return expansions;
            });

            SelectExpandClause result = BinderForPerson.Bind(new ExpandToken(expandSource), new SelectToken(selectSource));

            Assert.Equal(1, selectEnumerations);
            Assert.Equal(1, expandEnumerations);
            Assert.Equal(count == 0, result.AllSelected);
            Assert.Equal(count, result.SelectedItems.OfType<ExpandedNavigationSelectItem>().Count());
            Assert.Equal(count, result.SelectedItems.OfType<PathSelectItem>().Count());
            Assert.Equal(selections.Select(term => term.PathToProperty.Identifier), result.SelectedItems.OfType<PathSelectItem>().Select(item => item.SelectedPath.LastSegment.Identifier));
            Assert.Equal(expansions.Select(term => term.PathToProperty.Identifier), result.SelectedItems.OfType<ExpandedNavigationSelectItem>().Select(item => item.PathToNavigationProperty.LastSegment.Identifier));
        }

        [Fact]
        public void FailedSelectionDoesNotPublishWildcardOwnershipToAnotherBinding()
        {
            var savedToken = new SelectExpandParser("Name,*", ODataUriParserSettings.DefaultSelectExpandLimit).ParseSelect();
            WildcardSelectItem saved = Assert.IsType<WildcardSelectItem>(Assert.Single(BinderForPerson.Bind(null, savedToken).SelectedItems));
            var invalid = new SelectExpandParser("Name,*,Missing", ODataUriParserSettings.DefaultSelectExpandLimit).ParseSelect();
            Assert.Throws<ODataException>(() => BinderForPerson.Bind(null, invalid));
            var valid = new SelectExpandParser("Birthdate", ODataUriParserSettings.DefaultSelectExpandLimit).ParseSelect();
            SelectExpandClause result = BinderForPerson.Bind(null, valid);
            Assert.False(result.AllSelected);
            Assert.Equal("Birthdate", Assert.IsType<PathSelectItem>(Assert.Single(result.SelectedItems)).SelectedPath.LastSegment.Identifier);
            Assert.Equal("Name", Assert.IsType<PathSelectItem>(Assert.Single(saved.SubsumedSelectItems)).SelectedPath.LastSegment.Identifier);
        }

        [Fact]
        public void FirstWildcardRetainsDerivedCollectionAndNavigationPaths()
        {
            var token = new SelectExpandParser("Name,*,Fully.Qualified.Namespace.Employee/WorkEmail,*,RelatedSSNs,*,MyDog", ODataUriParserSettings.DefaultSelectExpandLimit).ParseSelect();
            SelectExpandClause result = BinderForPerson.Bind(null, SelectTreeNormalizer.NormalizeSelectTree(token));
            WildcardSelectItem[] wildcards = result.SelectedItems.Cast<WildcardSelectItem>().ToArray();
            Assert.Equal(3, wildcards.Length);
            PathSelectItem[] subsumed = wildcards[0].SubsumedSelectItems.Cast<PathSelectItem>().ToArray();
            Assert.Equal(new[] { "Name", "WorkEmail", "RelatedSSNs", "MyDog" }, subsumed.Select(item => item.SelectedPath.LastSegment.Identifier));
            Assert.Same(HardCodedTestModel.GetEmployeeType(), Assert.IsType<TypeSegment>(subsumed[1].SelectedPath.FirstSegment).EdmType);
            Assert.Equal(2, subsumed[1].SelectedPath.Count);
            Assert.True(Assert.IsType<PropertySegment>(subsumed[2].SelectedPath.LastSegment).Property.Type.IsCollection());
            Assert.IsType<NavigationPropertySegment>(subsumed[3].SelectedPath.LastSegment);
            Assert.All(wildcards.Skip(1), wildcard => Assert.Empty(wildcard.SubsumedSelectItems));
        }

        internal readonly ODataUriParserConfiguration V4configuration = new ODataUriParserConfiguration(HardCodedTestModel.TestModel);

        public SelectExpandBinderTests()
        {
            BinderForPerson = new SelectExpandBinder(this.V4configuration,
                new ODataPathInfo(HardCodedTestModel.GetPersonType(), HardCodedTestModel.GetPeopleSet()), null);
            BinderForAddress = new SelectExpandBinder(this.V4configuration,
                new ODataPathInfo(HardCodedTestModel.GetAddressType(), null), null);
        }

        /// <summary>
        /// ~/.../People?$expand=...&$select=...
        /// </summary>
        internal SelectExpandBinder BinderForPerson { get; }

        /// <summary>
        ///  ~/.../.../Address?$expand=...&$select=...
        /// </summary>
        internal SelectExpandBinder BinderForAddress { get; }

        [Fact]
        public void ConfigurationCannotBeNull()
        {
            // Arrange & At & Assert
            Assert.Throws<ArgumentNullException>("configuration",
                () => new SelectExpandBinder(null, new ODataPathInfo(null, HardCodedTestModel.GetPeopleSet()), null));
        }

        [Fact]
        public void TargetEdmTypeCannotBeNull()
        {
            // Arrange & At & Assert
            Assert.Throws<ArgumentNullException>("edmType",
                () => new SelectExpandBinder(this.V4configuration, new ODataPathInfo(null, HardCodedTestModel.GetPeopleSet()), null));
        }

        [Fact]
        public void TargetEdmTypeIsSetCorrectly()
        {
            // Arrange & Act & Assert
            Assert.Same(HardCodedTestModel.GetPersonType(), BinderForPerson.EdmType);
        }

        [Fact]
        public void TargetNavigationSourceCanBeNull()
        {
            // Arrange & Act
            SelectExpandBinder binder = new SelectExpandBinder(this.V4configuration, new ODataPathInfo(ModelBuildingHelpers.BuildValidEntityType(), null), null);

            // Assert
            Assert.Null(binder.NavigationSource);
        }

        [Fact]
        public void ModelIsSetCorrectly()
        {
            // Arrange & Act & Assert
            Assert.Same(HardCodedTestModel.TestModel, BinderForPerson.Model);
        }

        [Fact]
        public void BindReturnsNotNullForNullExpandAndSelect()
        {
            // Arrange & Act
            SelectExpandClause clause = BinderForPerson.Bind(expandToken: null, selectToken: null);

            // Assert
            Assert.NotNull(clause);
            Assert.True(clause.AllSelected);
            Assert.Empty(clause.SelectedItems);
        }

        [Fact]
        public void SelectedAndExpandedNavPropProduceExpandedNavPropSelectionItemAndPathSelectionItem()
        {
            // Arrange: $select=MyDog&$expand=MyDog
            ExpandTermToken innerExpandTermToken = new ExpandTermToken(new NonSystemToken("MyDog", null, null));
            ExpandToken expandToken = new ExpandToken(new ExpandTermToken[] { innerExpandTermToken });

            SelectTermToken innerSelectTermToken = new SelectTermToken(new NonSystemToken("MyDog", null, null));
            SelectToken selectToken = new SelectToken(new SelectTermToken[] { innerSelectTermToken });

            // Act
            SelectExpandClause clause = BinderForPerson.Bind(expandToken, selectToken);

            // Assert
            Assert.NotNull(clause);
            Assert.False(clause.AllSelected);
            Assert.Equal(2, clause.SelectedItems.Count());

            clause.SelectedItems.First().ShouldBeExpansionFor(HardCodedTestModel.GetPersonMyDogNavProp());
            clause.SelectedItems.Last().ShouldBePathSelectionItem(new ODataPath(new NavigationPropertySegment(HardCodedTestModel.GetPersonMyDogNavProp(), HardCodedTestModel.GetPeopleSet())));
        }

        [Fact]
        public void SelectWildcardStoresSubsumed()
        {
            // Arrange: $select=Name,*,Birthdate
            SelectToken selectToken = new SelectToken(
                new SelectTermToken[]
                {
                    new SelectTermToken(new NonSystemToken("Name", null, null)),
                    new SelectTermToken(new NonSystemToken("*", null, null)),
                    new SelectTermToken(new NonSystemToken("Birthdate", null, null)),
                });


            // Act
            SelectExpandClause clause = BinderForPerson.Bind(expandToken: null, selectToken);

            // Assert
            Assert.NotNull(clause);
            Assert.False(clause.AllSelected);
            WildcardSelectItem wildcardSelectItem = Assert.Single(clause.SelectedItems) as WildcardSelectItem;
            Assert.NotNull(wildcardSelectItem);

            SelectItem[] subsumedSelectItems = wildcardSelectItem.SubsumedSelectItems.ToArray();
            Assert.Equal(2, subsumedSelectItems.Length);
            subsumedSelectItems[0].ShouldBePathSelectionItem(new ODataPath(new PropertySegment(HardCodedTestModel.GetPersonNameProp())));
            subsumedSelectItems[1].ShouldBePathSelectionItem(new ODataPath(new PropertySegment(HardCodedTestModel.GetPersonBirthdateProp())));
        }

        #region helpers
        public static ExpandToken ParseExpandToken(string expand)
        {
            SelectExpandParser parser = new SelectExpandParser(expand, ODataUriParserSettings.DefaultSelectExpandLimit);
            return parser.ParseExpand();
        }

        public static SelectToken ParseSelectToken(string select)
        {
            SelectExpandParser parser = new SelectExpandParser(select, ODataUriParserSettings.DefaultSelectExpandLimit);
            return parser.ParseSelect();
        }
        #endregion
    }
}
