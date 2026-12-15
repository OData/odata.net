//---------------------------------------------------------------------
// <copyright file="ExpandTreeNormalizerTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Xunit;

namespace Microsoft.OData.Tests.UriParser.Binders
{
    public class ExpandTreeNormalizerTests
    {
        [Fact]
        public void NormalizationRetainsNullEmptyAndDirectHelperPreconditions()
        {
            Assert.Null(ExpandTreeNormalizer.NormalizeExpandTree(null));
            Assert.Null(ExpandTreeNormalizer.NormalizePaths(null));
            Assert.Empty(ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(null)).ExpandTerms);
            Assert.Throws<NullReferenceException>(() => ExpandTreeNormalizer.CombineTerms((ExpandToken)null));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void NormalizeRootConsumesEmptyLeafAndFallbackSourcesOnce(int count)
        {
            var terms = Enumerable.Range(0, count).Select(i => new ExpandTermToken(new NonSystemToken("Child" + i, null, new NonSystemToken("Root" + i, null, null)))).ToArray();
            var source = new SingleEnumeration<ExpandTermToken>(terms);
            ExpandTermToken[] normalized = ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(source)).ExpandTerms.ToArray();
            Assert.Equal(1, source.Enumerations);
            Assert.Equal(count, normalized.Length);
            for (int i = 0; i < count; i++)
            {
                Assert.Same(terms[i], normalized[i]);
                Assert.Equal("Root" + i, normalized[i].PathToProperty.Identifier);
                Assert.Equal("Child" + i, normalized[i].PathToProperty.NextToken.Identifier);
                Assert.Null(normalized[i].PathToProperty.NextToken.NextToken);
            }
        }

        [Fact]
        public void SingleLeafRetainsIdentityNamedArgumentsAndEveryOption()
        {
            var arguments = new[] { new NamedValue("name", new LiteralToken(7)) };
            var leafPath = new NonSystemToken("Child", arguments, new NonSystemToken("Root", null, null));
            var filter = new LiteralToken(true);
            var orderBy = new[] { new OrderByToken(new EndPathToken("Id", null), OrderByDirection.Descending) };
            var search = new StringLiteralToken("term");
            var compute = new ComputeToken(new[] { new ComputeExpressionToken(new EndPathToken("Id", null), "NextId") });
            IEnumerable<QueryToken> apply = new UriQueryExpressionParser(50).ParseApply("aggregate(Id with sum as Total)");
            var leaf = new ExpandTermToken(leafPath, filter, orderBy, 2, 1, true, 3, search, null, null, compute, apply);
            ExpandTermToken result = Assert.Single(ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(new[] { leaf })).ExpandTerms);
            Assert.Same(leaf, result);
            Assert.Equal("Root", result.PathToProperty.Identifier);
            Assert.Same(leafPath, result.PathToProperty.NextToken);
            Assert.Same(arguments[0], Assert.Single(((NonSystemToken)result.PathToProperty.NextToken).NamedValues));
            Assert.Null(result.PathToProperty.NextToken.NextToken);
            Assert.Same(filter, result.FilterOption);
            Assert.Same(orderBy, result.OrderByOptions);
            Assert.Equal(2, result.TopOption);
            Assert.Equal(1, result.SkipOption);
            Assert.True(result.CountQueryOption);
            Assert.Equal(3, result.LevelsOption);
            Assert.Same(search, result.SearchOption);
            Assert.Same(compute, result.ComputeOption);
            Assert.Same(apply, result.ApplyOptions);
            Assert.Null(result.SelectOption);
            Assert.Null(result.ExpandOption);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void SingleRootRetainsSelectAndExpandNormalization(bool expand, bool empty)
        {
            var path = new NonSystemToken("Child", null, new NonSystemToken("Root", null, null));
            var selectedPath = new NonSystemToken("Leaf", null, new NonSystemToken("Property", null, null));
            SelectToken select = expand ? null : new SelectToken(empty ? Array.Empty<SelectTermToken>() : new[] { new SelectTermToken(selectedPath) });
            ExpandToken childExpand = expand ? new ExpandToken(empty ? Array.Empty<ExpandTermToken>() : new[] { new ExpandTermToken(selectedPath) }) : null;
            var term = new ExpandTermToken(path, select, childExpand);
            ExpandTermToken result = Assert.Single(ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(new[] { term })).ExpandTerms);
            if (expand)
            {
                Assert.NotSame(term, result);
            }
            else
            {
                Assert.Same(term, result);
            }

            Assert.Equal("Root", result.PathToProperty.Identifier);
            Assert.Equal("Child", result.PathToProperty.NextToken.Identifier);
            if (expand)
            {
                Assert.NotNull(result.ExpandOption);
                Assert.Null(result.SelectOption);
                Assert.Equal(empty ? 0 : 1, result.ExpandOption.ExpandTerms.Count());
                if (!empty)
                {
                    PathSegmentToken nested = Assert.Single(result.ExpandOption.ExpandTerms).PathToProperty;
                    Assert.Equal("Property", nested.Identifier);
                    Assert.Equal("Leaf", nested.NextToken.Identifier);
                }
            }
            else
            {
                Assert.NotNull(result.SelectOption);
                Assert.Null(result.ExpandOption);
                Assert.Equal(empty ? 0 : 1, result.SelectOption.Properties.Count());
                if (!empty)
                {
                    PathSegmentToken selected = Assert.Single(result.SelectOption.Properties);
                    Assert.Equal("Property", selected.Identifier);
                    Assert.Equal("Leaf", selected.NextToken.Identifier);
                }
            }
        }

        [Fact]
        public void RootEnumerationFailurePrecedesPathMutation()
        {
            var originalTail = new NonSystemToken("Root", null, null);
            var originalPath = new NonSystemToken("Child", null, originalTail);
            var first = new ExpandTermToken(originalPath);
            var failure = new InvalidOperationException("Root enumeration stopped.");
            IEnumerable<ExpandTermToken> source = Enumerable.Range(0, 2).Select(i => i == 0 ? first : throw failure);
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(source))));
            Assert.Same(originalPath, first.PathToProperty);
            Assert.Same(originalTail, originalPath.NextToken);
            Assert.Null(originalTail.NextToken);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void EmptyAndSingleLeafNormalizationAvoidsMergeAllocations(int count)
        {
            var terms = count == 0 ? Array.Empty<ExpandTermToken>() : new[] { new ExpandTermToken(new NonSystemToken("Leaf", null, null)) };
            var input = new ExpandToken(terms);
            for (int i = 0; i < 32; i++)
            {
                ExpandTreeNormalizer.NormalizeExpandTree(input);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            ExpandToken result = null;
            for (int i = 0; i < 100; i++)
            {
                result = ExpandTreeNormalizer.NormalizeExpandTree(input);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(count, result.ExpandTerms.Count());
            if (count != 0)
            {
                Assert.Same(terms[0], Assert.Single(result.ExpandTerms));
            }

            Assert.True(allocated < 512L * 100, $"Allocated {allocated / 100} bytes per normalization for {count} terms.");
        }

        [Fact]
        public void NormalizeExpandConsumesEachSourceOnceBeforeIndexing()
        {
            var paths = new SingleEnumeration<SelectTermToken>(new[] { new SelectTermToken(new NonSystemToken("P", null, null)), new SelectTermToken(new NonSystemToken("P", null, null)) });
            var leaves = new SingleEnumeration<ExpandTermToken>(new[] { new ExpandTermToken(new NonSystemToken("Leaf", null, null)) });
            var shared = new ExpandTermToken(new NonSystemToken("Root", null, null), new SelectToken(paths), new ExpandToken(leaves));
            var roots = new SingleEnumeration<ExpandTermToken>(new[] { shared, shared, new ExpandTermToken(new NonSystemToken("Root", null, null)) });
            ExpandToken normalized = ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(roots));
            ExpandTermToken root = Assert.Single(normalized.ExpandTerms);
            Assert.Equal("P", Assert.Single(root.SelectOption.Properties).Identifier);
            Assert.Equal("Leaf", Assert.Single(root.ExpandOption.ExpandTerms).PathToNavigationProp.Identifier);
            Assert.Equal(1, roots.Enumerations);
            Assert.Equal(1, leaves.Enumerations);
            Assert.Equal(1, paths.Enumerations);
        }

        [Fact]
        public void ExpandMergeUsesIdentifierPathEqualityAndPreferredRepresentatives()
        {
            var originalPath = new NonSystemToken("Child", new[] { new NamedValue("name", new LiteralToken(1)) }, new NonSystemToken("Tail", null, null));
            var incomingPath = new NonSystemToken("Child", new[] { new NamedValue("other", new LiteralToken(2)) }, new NonSystemToken("Tail", null, null));
            var differentCase = new ExpandTermToken(new NonSystemToken("child", null, new NonSystemToken("Tail", null, null)));
            var untouched = new ExpandTermToken(new NonSystemToken("Unique", null, null));
            var first = new ExpandTermToken(originalPath, null, null, 1, null, null, null, null, null, null);
            var second = new ExpandTermToken(incomingPath, null, null, 2, null, null, null, null, null, null);
            ExpandTermToken[] terms = ExpandTreeNormalizer.CombineTerms(new ExpandToken(new[] { first, untouched, differentCase, second })).ExpandTerms.ToArray();
            Assert.Equal(3, terms.Length);
            Assert.Same(incomingPath, terms[0].PathToNavigationProp);
            Assert.Equal(2, terms[0].TopOption);
            Assert.Same(untouched, terms[1]);
            Assert.Same(differentCase, terms[2]);
        }

        [Fact]
        public void RawChildMergesRetainDuplicateOccurrencePrecedence()
        {
            var firstGrandchild = new ExpandTermToken(new NonSystemToken("Grand", null, null), null, null, 100, null, null, null, null, null, null);
            var secondGrandchild = new ExpandTermToken(new NonSystemToken("Grand", null, null), null, null, 200, null, null, null, null, null, null);
            var thirdGrandchild = new ExpandTermToken(new NonSystemToken("Grand", null, null), null, null, 300, null, null, null, null, null, null);
            var firstChild = new ExpandTermToken(new NonSystemToken("Child", null, null), null, null, 10, null, null, null, null, null, new ExpandToken(new[] { firstGrandchild }));
            var secondChild = new ExpandTermToken(new NonSystemToken("Child", null, null), null, null, 20, null, null, null, null, null, new ExpandToken(new[] { secondGrandchild }));
            var thirdChild = new ExpandTermToken(new NonSystemToken("Child", null, null), null, null, 30, null, null, null, null, null, new ExpandToken(new[] { thirdGrandchild }));
            var left = new ExpandTermToken(new NonSystemToken("Root", null, null), null, new ExpandToken(new[] { firstChild }));
            var right = new ExpandTermToken(new NonSystemToken("Root", null, null), null, new ExpandToken(new[] { secondChild, thirdChild }));
            ExpandTermToken child = Assert.Single(ExpandTreeNormalizer.CombineChildNodes(left, right));
            Assert.Equal(30, child.TopOption);
            Assert.Equal(100, Assert.Single(child.ExpandOption.ExpandTerms).TopOption);
            ExpandTermToken direct = ExpandTreeNormalizer.CombineTerms(left, right);
            Assert.Equal(30, Assert.Single(direct.ExpandOption.ExpandTerms).TopOption);
            Assert.Equal(100, Assert.Single(direct.ExpandOption.ExpandTerms.First().ExpandOption.ExpandTerms).TopOption);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DuplicateExpandRetainsEveryPreferredOption(bool normalize)
        {
            var filter = new LiteralToken(true);
            var orderBy = new[] { new OrderByToken(new EndPathToken("Id", null), OrderByDirection.Descending) };
            var search = new StringLiteralToken("term");
            var compute = new ComputeToken(new[] { new ComputeExpressionToken(new EndPathToken("Id", null), "NextId") });
            IEnumerable<QueryToken> apply = new UriQueryExpressionParser(50).ParseApply("aggregate(Id with sum as Total)");
            var preferred = new ExpandTermToken(new NonSystemToken("Root", null, null), filter, orderBy, 2, 1, true, 3, search, new SelectToken(new[] { new NonSystemToken("Id", null, null) }), new ExpandToken(new[] { new ExpandTermToken(new NonSystemToken("Child", null, null)) }), compute, apply);
            var input = new ExpandToken(new[] { new ExpandTermToken(new NonSystemToken("Root", null, null)), preferred });
            ExpandToken result = normalize ? ExpandTreeNormalizer.NormalizeExpandTree(input) : ExpandTreeNormalizer.CombineTerms(input);
            ExpandTermToken root = Assert.Single(result.ExpandTerms);
            Assert.Same(filter, root.FilterOption);
            Assert.Same(orderBy, root.OrderByOptions);
            Assert.Equal(2, root.TopOption);
            Assert.Equal(1, root.SkipOption);
            Assert.True(root.CountQueryOption);
            Assert.Equal(3, root.LevelsOption);
            Assert.Same(search, root.SearchOption);
            Assert.Same(compute, root.ComputeOption);
            Assert.Same(apply, root.ApplyOptions);
            Assert.Equal("Id", Assert.Single(root.SelectOption.Properties).Identifier);
            Assert.Equal("Child", Assert.Single(root.ExpandOption.ExpandTerms).PathToNavigationProp.Identifier);
        }

        private sealed class SingleEnumeration<T> : IEnumerable<T>
        {
            private readonly IEnumerable<T> values;
            public SingleEnumeration(IEnumerable<T> values) { this.values = values; }
            public int Enumerations { get; private set; }
            public IEnumerator<T> GetEnumerator()
            {
                if (++Enumerations != 1)
                {
                    throw new InvalidOperationException("The source was enumerated more than once.");
                }

                return values.GetEnumerator();
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        [Theory]
        [InlineData(128, false, false, false)]
        [InlineData(256, false, false, false)]
        [InlineData(512, false, false, false)]
        [InlineData(128, true, false, false)]
        [InlineData(256, true, false, false)]
        [InlineData(512, true, false, false)]
        [InlineData(128, true, true, false)]
        [InlineData(256, true, true, false)]
        [InlineData(512, true, true, false)]
        [InlineData(128, false, false, true)]
        [InlineData(256, false, false, true)]
        [InlineData(512, false, false, true)]
        [InlineData(128, true, false, true)]
        [InlineData(256, true, false, true)]
        [InlineData(512, true, false, true)]
        [InlineData(128, true, true, true)]
        [InlineData(256, true, true, true)]
        [InlineData(512, true, true, true)]
        public void DuplicateExpandAllocatesForInputNotAccumulatedChildren(int count, bool growing, bool selects, bool normalize)
        {
            var terms = new List<ExpandTermToken>();
            if (!growing)
            {
                terms.Add(new ExpandTermToken(new NonSystemToken("Root", null, null), null, new ExpandToken(Enumerable.Range(0, count).Select(i => new ExpandTermToken(new NonSystemToken("Child" + i, null, null))).ToArray())));
            }

            for (int i = 0; i < count; i++)
            {
                SelectToken select = selects ? new SelectToken(new[] { new NonSystemToken("Property" + i, null, null) }) : null;
                ExpandToken children = growing && !selects ? new ExpandToken(new[] { new ExpandTermToken(new NonSystemToken("Child" + i, null, null)) }) : null;
                terms.Add(new ExpandTermToken(new NonSystemToken("Root", null, null), select, children));
            }

            var input = new ExpandToken(terms);
            var warm = new ExpandToken(new[] { new ExpandTermToken(new NonSystemToken("Warm", null, null)), new ExpandTermToken(new NonSystemToken("Warm", null, null)) });
            if (normalize)
            {
                ExpandTreeNormalizer.NormalizeExpandTree(warm);
            }
            else
            {
                ExpandTreeNormalizer.CombineTerms(warm);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            ExpandToken result = normalize ? ExpandTreeNormalizer.NormalizeExpandTree(input) : ExpandTreeNormalizer.CombineTerms(input);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            ExpandTermToken root = Assert.Single(result.ExpandTerms);
            if (selects)
            {
                Assert.Equal(count, root.SelectOption.Properties.Count());
                Assert.Equal("Property" + (count - 1), root.SelectOption.Properties.First().Identifier);
            }
            else
            {
                Assert.Equal(count, root.ExpandOption.ExpandTerms.Count());
            }

            Assert.True(allocated <= 4096L * count + 16384, $"Allocated {allocated} bytes for {count} contributions (growing={growing}, selects={selects}, normalize={normalize}).");
        }

        [Theory]
        [InlineData(128, 4)]
        [InlineData(256, 8)]
        [InlineData(128, 16)]
        public void NestedDuplicateNormalizationRetainsOrderWithInputProportionalAllocation(int count, int depth)
        {
            var terms = new List<ExpandTermToken>();
            for (int i = 0; i < count; i++)
            {
                var term = new ExpandTermToken(new NonSystemToken("Leaf" + i, null, null));
                for (int level = depth - 1; level >= 0; level--)
                {
                    term = new ExpandTermToken(new NonSystemToken("N" + level, null, null), null, new ExpandToken(new[] { term, new ExpandTermToken(new NonSystemToken("Sibling" + level + "_" + i, null, null)) }));
                }

                terms.Add(term);
            }

            ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(new[] { new ExpandTermToken(new NonSystemToken("Warm", null, null)) }));
            var input = new ExpandToken(terms);
            long before = GC.GetAllocatedBytesForCurrentThread();
            ExpandToken result = ExpandTreeNormalizer.NormalizeExpandTree(input);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            ExpandTermToken current = Assert.Single(result.ExpandTerms);
            Assert.True(allocated <= 4096L * count * depth + 16384, $"Allocated {allocated} bytes for {count} contributions at depth {depth}.");
            for (int level = 0; level < depth; level++)
            {
                Assert.Equal("N" + level, current.PathToNavigationProp.Identifier);
                ExpandTermToken[] children = current.ExpandOption.ExpandTerms.ToArray();
                Assert.Equal(level == depth - 1 ? count * 2 : count + 1, children.Length);
                IEnumerable<int> order = level % 2 == 0 ? Enumerable.Range(0, count).Reverse() : Enumerable.Range(0, count);
                Assert.Equal(order.Select(i => "Sibling" + level + "_" + i), children.Where(child => child.PathToNavigationProp.Identifier.StartsWith("Sibling", StringComparison.Ordinal)).Select(child => child.PathToNavigationProp.Identifier));
                if (level != depth - 1)
                {
                    current = Assert.Single(children, child => child.PathToNavigationProp.Identifier == "N" + (level + 1));
                }
                else
                {
                    Assert.Equal(order.Select(i => "Leaf" + i), children.Where(child => child.PathToNavigationProp.Identifier.StartsWith("Leaf", StringComparison.Ordinal)).Select(child => child.PathToNavigationProp.Identifier));
                }
            }
        }

        [Fact]
        public void DuplicateExpandPreservesAlternatingOptionsAndChildOrder()
        {
            var terms = new List<ExpandTermToken>();
            for (int i = 1; i <= 3; i++)
            {
                var grandchild = new ExpandTermToken(new NonSystemToken("K", null, null), null, null, i * 100, null, null, null, null, null, null);
                var grandSibling = new ExpandTermToken(new NonSystemToken("G" + i, null, null));
                var child = new ExpandTermToken(new NonSystemToken("X", null, null), null, null, i * 10, null, null, null, null, new SelectToken(new[] { new NonSystemToken("P" + i, null, null), new NonSystemToken("Shared", null, null) }), new ExpandToken(new[] { grandchild, grandSibling }));
                terms.Add(new ExpandTermToken(new NonSystemToken("Root", null, null), null, null, i, null, null, null, null, null, new ExpandToken(new[] { child, new ExpandTermToken(new NonSystemToken("S" + i, null, null)) })));
            }

            ExpandTermToken root = Assert.Single(ExpandTreeNormalizer.CombineTerms(new ExpandToken(terms)).ExpandTerms);
            Assert.Equal(3, root.TopOption);
            Assert.Equal(new[] { "X", "S3", "S2", "S1" }, root.ExpandOption.ExpandTerms.Select(term => term.PathToNavigationProp.Identifier));
            ExpandTermToken x = root.ExpandOption.ExpandTerms.First();
            Assert.Equal(10, x.TopOption);
            Assert.Equal(new[] { "P1", "Shared", "P2", "P3" }, x.SelectOption.Properties.Select(path => path.Identifier));
            Assert.Equal(new[] { "K", "G1", "G2", "G3" }, x.ExpandOption.ExpandTerms.Select(term => term.PathToNavigationProp.Identifier));
            Assert.Equal(300, x.ExpandOption.ExpandTerms.First().TopOption);
        }

        [Fact]
        public void DuplicateExpandPreservesNullAndEmptyOptions()
        {
            var selected = new SelectToken(new[] { new NonSystemToken("P", null, null), new NonSystemToken("P", null, null) });
            var unique = new ExpandTermToken(new NonSystemToken("Unique", null, null), selected, null);
            var before = new ExpandTermToken(new NonSystemToken("Root", null, null), null, null, 2, 1, true, 3, null, selected, null);
            var after = new ExpandTermToken(new NonSystemToken("Root", null, null));
            ExpandTermToken[] results = ExpandTreeNormalizer.CombineTerms(new ExpandToken(new[] { before, after, unique })).ExpandTerms.ToArray();
            Assert.Null(results[0].TopOption);
            Assert.Null(results[0].SkipOption);
            Assert.Null(results[0].CountQueryOption);
            Assert.Null(results[0].LevelsOption);
            Assert.NotNull(results[0].ExpandOption);
            Assert.Empty(results[0].ExpandOption.ExpandTerms);
            Assert.Same(selected, results[0].SelectOption);
            Assert.Same(unique, results[1]);
            Assert.Null(results[1].ExpandOption);
            Assert.Equal(2, results[1].SelectOption.Properties.Count());
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public void NormalizeSharedTokensCompletesPathMutationBeforeCombination(int count)
        {
            SelectToken select = new SelectToken(new[] { new NonSystemToken("Value", null, new NonSystemToken("Property", null, null)) });
            ExpandTermToken shared = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), select, null);
            ExpandToken result = ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(Enumerable.Repeat(shared, count)));
            ExpandTermToken root = Assert.Single(result.ExpandTerms);
            Assert.Equal("Parent", root.PathToNavigationProp.Identifier);
            Assert.Equal("Child", root.PathToNavigationProp.NextToken.Identifier);
            Assert.Null(root.PathToNavigationProp.NextToken.NextToken);
            Assert.Same(shared.PathToProperty, root.PathToProperty);
            PathSegmentToken selected = Assert.Single(root.SelectOption.Properties);
            Assert.Equal("Property", selected.Identifier);
            Assert.Equal("Value", selected.NextToken.Identifier);
            Assert.Null(selected.NextToken.NextToken);
            Assert.NotNull(root.ExpandOption);
            Assert.Empty(root.ExpandOption.ExpandTerms);
        }

        [Theory]
        [InlineData(2, false)]
        [InlineData(3, false)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        public void NormalizeNestedSharedTokensOnceAcrossParents(int count, bool shareExpand)
        {
            SelectToken select = new SelectToken(new[] { new NonSystemToken("Value", null, new NonSystemToken("Property", null, null)) });
            ExpandTermToken leaf = new ExpandTermToken(new NonSystemToken("Leaf", null, new NonSystemToken("Branch", null, null)));
            ExpandTermToken shared = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), select, new ExpandToken(new[] { leaf }));
            ExpandToken sharedExpand = new ExpandToken(new[] { shared });
            ExpandTermToken[] parents = Enumerable.Range(0, count).Select(i => new ExpandTermToken(new NonSystemToken("Root" + i, null, null), null, shareExpand ? sharedExpand : new ExpandToken(new[] { shared }))).ToArray();

            ExpandTermToken[] roots = ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(parents)).ExpandTerms.ToArray();

            Assert.Equal(count, roots.Length);
            for (int i = 0; i < count; i++)
            {
                Assert.Equal("Root" + i, roots[i].PathToProperty.Identifier);
                ExpandTermToken child = Assert.Single(roots[i].ExpandOption.ExpandTerms);
                Assert.Equal("Parent", child.PathToProperty.Identifier);
                Assert.Equal("Child", child.PathToProperty.NextToken.Identifier);
                Assert.Null(child.PathToProperty.NextToken.NextToken);
                PathSegmentToken selected = Assert.Single(child.SelectOption.Properties);
                Assert.Equal("Property", selected.Identifier);
                Assert.Equal("Value", selected.NextToken.Identifier);
                Assert.Null(selected.NextToken.NextToken);
                ExpandTermToken normalizedLeaf = Assert.Single(child.ExpandOption.ExpandTerms);
                Assert.Same(leaf, normalizedLeaf);
                Assert.Equal("Branch", normalizedLeaf.PathToProperty.Identifier);
                Assert.Equal("Leaf", normalizedLeaf.PathToProperty.NextToken.Identifier);
                Assert.Null(normalizedLeaf.PathToProperty.NextToken.NextToken);
            }
        }

        [Fact]
        public void NormalizeDistinctTokensWithEqualPathsRetainsPreferredOptions()
        {
            SelectToken firstSelect = new SelectToken(new[] { new NonSystemToken("First", null, new NonSystemToken("Property", null, null)) });
            SelectToken secondSelect = new SelectToken(new[] { new NonSystemToken("Second", null, new NonSystemToken("Property", null, null)) });
            ExpandTermToken first = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), null, null, 1, null, null, null, null, firstSelect, null);
            ExpandTermToken second = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), null, null, 2, null, null, null, null, secondSelect, null);

            ExpandTermToken root = Assert.Single(ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(new[] { first, second })).ExpandTerms);

            Assert.Equal("Parent", first.PathToProperty.Identifier);
            Assert.Equal("Parent", second.PathToProperty.Identifier);
            Assert.Equal("Child", first.PathToProperty.NextToken.Identifier);
            Assert.Equal("Child", second.PathToProperty.NextToken.Identifier);
            Assert.Same(second.PathToProperty, root.PathToProperty);
            Assert.Equal(2, root.TopOption);
            PathSegmentToken[] selected = root.SelectOption.Properties.ToArray();
            Assert.Equal(new[] { "Property", "Property" }, selected.Select(path => path.Identifier));
            Assert.Equal(new[] { "Second", "First" }, selected.Select(path => path.NextToken.Identifier));
            Assert.All(selected, path => Assert.Null(path.NextToken.NextToken));
        }

        [Fact]
        public void NormalizeSharedOccurrencesRetainsPreferredOptions()
        {
            ExpandTermToken shared = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), null, null, 1, null, null, null, null, null, null);
            ExpandTermToken other = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), null, null, 2, null, null, null, null, null, null);

            ExpandTermToken root = Assert.Single(ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(new[] { shared, other, shared })).ExpandTerms);

            Assert.Equal("Parent", root.PathToProperty.Identifier);
            Assert.Equal("Child", root.PathToProperty.NextToken.Identifier);
            Assert.Null(root.PathToProperty.NextToken.NextToken);
            Assert.Same(shared.PathToProperty, root.PathToProperty);
            Assert.Equal(1, root.TopOption);
        }

        [Fact]
        public void NormalizeSharedTokenTrackingIsLocalToEachInvocation()
        {
            SelectToken select = new SelectToken(new[] { new SelectTermToken(new NonSystemToken("Value", null, new NonSystemToken("Property", null, null))) });
            ExpandTermToken term = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), select, null);
            ExpandToken input = new ExpandToken(new[] { term });

            Assert.Same(term, Assert.Single(ExpandTreeNormalizer.NormalizeExpandTree(input).ExpandTerms));
            Assert.Equal("Parent", term.PathToProperty.Identifier);
            Assert.Equal("Property", Assert.Single(term.SelectOption.Properties).Identifier);

            Assert.Same(term, Assert.Single(ExpandTreeNormalizer.NormalizeExpandTree(input).ExpandTerms));
            Assert.Equal("Child", term.PathToProperty.Identifier);
            Assert.Equal("Parent", term.PathToProperty.NextToken.Identifier);
            Assert.Null(term.PathToProperty.NextToken.NextToken);
            PathSegmentToken selected = Assert.Single(term.SelectOption.Properties);
            Assert.Equal("Value", selected.Identifier);
            Assert.Equal("Property", selected.NextToken.Identifier);
            Assert.Null(selected.NextToken.NextToken);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SingleExpandRetainsDuplicateSelectionsWithBaselineParity(bool normalizeTogether)
        {
            SelectTermToken first = new SelectTermToken(new NonSystemToken("Value", null, new NonSystemToken("Property", null, null)));
            SelectTermToken second = new SelectTermToken(new NonSystemToken("Value", null, new NonSystemToken("Property", null, null)));
            SelectToken select = new SelectToken(new[] { first, second });
            ExpandTermToken term = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), select, null);
            ExpandToken input = new ExpandToken(new[] { term });

            ExpandToken normalized = normalizeTogether ? ExpandTreeNormalizer.NormalizeExpandTree(input) : ExpandTreeNormalizer.CombineTerms(ExpandTreeNormalizer.NormalizePaths(input));

            ExpandTermToken root = Assert.Single(normalized.ExpandTerms);
            Assert.Same(term, root);
            Assert.Same(select, root.SelectOption);
            Assert.Equal("Parent", root.PathToProperty.Identifier);
            Assert.Equal("Child", root.PathToProperty.NextToken.Identifier);
            Assert.Null(root.PathToProperty.NextToken.NextToken);
            SelectTermToken[] selections = root.SelectOption.SelectTerms.ToArray();
            Assert.Equal(2, selections.Length);
            Assert.Same(first, selections[0]);
            Assert.Same(second, selections[1]);
            Assert.All(selections, selection =>
            {
                Assert.Equal("Property", selection.PathToProperty.Identifier);
                Assert.Equal("Value", selection.PathToProperty.NextToken.Identifier);
                Assert.Null(selection.PathToProperty.NextToken.NextToken);
            });
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NestedEnumerationFailureRetainsExistingMutationBoundary(bool selection)
        {
            var failure = new InvalidOperationException("Nested enumeration stopped.");
            var path = new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null));
            var childPath = new NonSystemToken("Leaf", null, new NonSystemToken("Branch", null, null));
            var selectPath = new NonSystemToken("Value", null, new NonSystemToken("Property", null, null));
            var child = new ExpandTermToken(childPath);
            var selected = new SelectTermToken(selectPath);
            var expands = Enumerable.Range(0, 2).Select(i => i == 0 ? child : throw failure);
            var selects = Enumerable.Range(0, 2).Select(i => i == 0 ? selected : throw failure);
            var root = new ExpandTermToken(path, selection ? new SelectToken(selects) : null, selection ? null : new ExpandToken(expands));
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(new[] { root }))));
            Assert.Equal("Parent", root.PathToProperty.Identifier);
            Assert.Same(path, root.PathToProperty.NextToken);
            Assert.Null(path.NextToken);
            Assert.Same(childPath, child.PathToProperty);
            Assert.Equal("Branch", childPath.NextToken.Identifier);
            Assert.Same(selectPath, selected.PathToProperty);
            Assert.Equal("Property", selectPath.NextToken.Identifier);

            var fresh = new ExpandTermToken(new NonSystemToken("Child", null, new NonSystemToken("Parent", null, null)), selection ? new SelectToken(new[] { selected }) : null, selection ? null : new ExpandToken(new[] { child }));
            ExpandTermToken result = Assert.Single(ExpandTreeNormalizer.NormalizeExpandTree(new ExpandToken(new[] { fresh })).ExpandTerms);
            Assert.Equal("Parent", result.PathToProperty.Identifier);
            Assert.Equal("Child", result.PathToProperty.NextToken.Identifier);
            if (selection)
            {
                PathSegmentToken normalized = Assert.Single(result.SelectOption.Properties);
                Assert.Equal("Property", normalized.Identifier);
                Assert.Equal("Value", normalized.NextToken.Identifier);
            }
            else
            {
                Assert.Same(child, Assert.Single(result.ExpandOption.ExpandTerms));
                Assert.Equal("Branch", child.PathToProperty.Identifier);
                Assert.Equal("Leaf", child.PathToProperty.NextToken.Identifier);
            }
        }

        [Theory]
        [InlineData("MyDog", "MyDog", false)]
        [InlineData("MyFriendsDogs", "MyFriendsDogs", true)]
        [InlineData("Fully.Qualified.Namespace.Manager/PaintingsInOffice", "PaintingsInOffice", true)]
        public void DuplicateExpandsRetainScalarCollectionAndDerivedPaths(string path, string navigation, bool collection)
        {
            var root = new Uri("http://example.test/");
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, root, new Uri(root, "People?$expand=" + path + "($select=*)," + path + "($select=*)"));
            SelectExpandClause clause = parser.ParseSelectAndExpand();
            var expansion = Assert.Single(clause.SelectedItems.OfType<ExpandedNavigationSelectItem>());
            var segment = Assert.IsType<NavigationPropertySegment>(expansion.PathToNavigationProperty.LastSegment);
            Assert.Equal(navigation, segment.Identifier);
            Assert.Equal(collection, segment.NavigationProperty.Type.IsCollection());
            Assert.IsType<WildcardSelectItem>(Assert.Single(expansion.SelectAndExpand.SelectedItems));
            Assert.Same(clause, parser.ParseSelectAndExpand());
            if (path.StartsWith("Fully.", StringComparison.Ordinal))
            {
                Assert.Same(HardCodedTestModel.GetManagerType(), Assert.IsType<TypeSegment>(expansion.PathToNavigationProperty.FirstSegment).EdmType);
                Assert.Equal(2, expansion.PathToNavigationProperty.Count);
            }
        }

        [Fact]
        public void NormalizeAnExpandOptionSyntaxTreeResultsInUnchangedOutput()
        {
            // Arrange: $expand=1($expand=2;)
            ExpandToken innerExpand = new ExpandToken(new ExpandTermToken[] { new ExpandTermToken(new NonSystemToken("2", null, null)) });
            ExpandToken expand = new ExpandToken(new ExpandTermToken[]{new ExpandTermToken(new NonSystemToken("1", null, null),
                                                                       null /*selectOption*/,
                                                                       innerExpand)});

            // Act
            ExpandToken normalizedExpand = ExpandTreeNormalizer.NormalizeExpandTree(expand);

            // Assert
            Assert.NotNull(normalizedExpand);
            ExpandTermToken term = Assert.Single(normalizedExpand.ExpandTerms);
            term.ShouldBeExpandTermToken("1", true);

            Assert.NotNull(term.ExpandOption);
            ExpandTermToken subTerm = Assert.Single(term.ExpandOption.ExpandTerms);
            subTerm.ShouldBeExpandTermToken("2", true);
            Assert.Null(subTerm.ExpandOption);
        }

        [Fact]
        public void NormalizeTreeWorksWhenPathsHaveArguments()
        {
            // Arrange: $expand=1(name=value)
            ExpandToken expand = new ExpandToken(new ExpandTermToken[]
            {
                new ExpandTermToken(new NonSystemToken("1", new NamedValue[] { new NamedValue("name", new LiteralToken("value")) }, null))
            });

            // Act
            ExpandToken normalizedExpand = ExpandTreeNormalizer.NormalizeExpandTree(expand);

            // Assert
            Assert.NotNull(normalizedExpand);
            ExpandTermToken term = Assert.Single(normalizedExpand.ExpandTerms).ShouldBeExpandTermToken("1", true);
            NonSystemToken token = Assert.IsType<NonSystemToken>(term.PathToNavigationProp);
            Assert.Single(token.NamedValues).ShouldBeNamedValue("name", "value");

            Assert.Null(term.ExpandOption);
        }

        [Fact]
        public void CombineTermsWorksOnASingleTerm()
        {
            // Arrange: $expand=stuff
            ExpandToken expand = new ExpandToken(new ExpandTermToken[] { new ExpandTermToken(new NonSystemToken("stuff", null, null)) });

            // Act
            ExpandToken combinedExpand = ExpandTreeNormalizer.CombineTerms(expand);

            // Assert
            Assert.NotNull(combinedExpand);
            Assert.Single(combinedExpand.ExpandTerms).ShouldBeExpandTermToken("stuff", false);
        }

        [Fact]
        public void CombineTermsWorksForMultipleTerms()
        {
            // Arrange: $expand=1($expand=2), 1($expand=3)
            List<ExpandTermToken> expandTerms = new List<ExpandTermToken>();
            var token2 = new NonSystemToken("2", null, null);
            var token3 = new NonSystemToken("3", null, null);
            expandTerms.Add(new ExpandTermToken(new NonSystemToken("1", /*namedValues*/null, /*nextToken*/null), /*SelectToken*/null, new ExpandToken(new List<ExpandTermToken>() { new ExpandTermToken(token2) })));
            expandTerms.Add(new ExpandTermToken(new NonSystemToken("1", /*namedValues*/null, /*nextToken*/null), /*SelectToken*/null, new ExpandToken(new List<ExpandTermToken>() { new ExpandTermToken(token3) })));
            ExpandToken expand = new ExpandToken(expandTerms);

            // Act
            ExpandToken combinedExpand = ExpandTreeNormalizer.CombineTerms(expand);

            // Assert
            Assert.NotNull(combinedExpand);
            ExpandTermToken term = Assert.Single(combinedExpand.ExpandTerms).ShouldBeExpandTermToken("1", true);
            Assert.Contains(term.ExpandOption.ExpandTerms, t => t.PathToNavigationProp == token2);
            Assert.Contains(term.ExpandOption.ExpandTerms, t => t.PathToNavigationProp == token3);
        }

        [Fact]
        public void InvertPathsActuallyInvertsPaths()
        {
            // Arrange: $expand=1/2
            ExpandToken expand = new ExpandToken(new ExpandTermToken[]
            {
                new ExpandTermToken(new NonSystemToken("2", null, new NonSystemToken("1", null, null)))
            });

            // Act
            ExpandToken invertedPaths = ExpandTreeNormalizer.NormalizePaths(expand);

            // Assert
            Assert.NotNull(invertedPaths);
            ExpandTermToken term = Assert.Single(invertedPaths.ExpandTerms).ShouldBeExpandTermToken("1", false);
            Assert.NotNull(term.PathToNavigationProp.NextToken);
            term.PathToNavigationProp.NextToken.ShouldBeNonSystemToken("2");
        }

        [Fact]
        public void InvertPathsKeepsExpandOptionsInvariant()
        {
            // Arrange: $expand=1($filter=filter, $orderby=orderby, $top=top, $skip=skip;)
            ExpandToken expand = new ExpandToken(
                new ExpandTermToken[] {
                    new ExpandTermToken(
                        new NonSystemToken("1", null, null),
                        new LiteralToken("filter"),
                        new OrderByToken []{ new OrderByToken(new LiteralToken("orderby"), OrderByDirection.Descending)},
                        1,
                        2,
                        false,
                        3,
                        new StringLiteralToken("searchme"),
                        new SelectToken(selectTerms: null),
                        new ExpandToken(null))
                }
            );

            // Act
            ExpandToken invertedPaths = ExpandTreeNormalizer.NormalizePaths(expand);

            // Assert
            Assert.NotNull(invertedPaths);
            ExpandTermToken invertedToken = Assert.Single(invertedPaths.ExpandTerms);
            invertedToken.ShouldBeExpandTermToken("1", true);
            invertedToken.FilterOption.ShouldBeLiteralQueryToken("filter");
            Assert.Single(invertedToken.OrderByOptions).Expression.ShouldBeLiteralQueryToken("orderby");
            Assert.Equal(OrderByDirection.Descending, Assert.Single(invertedToken.OrderByOptions).Direction);
            Assert.Equal(1, invertedToken.TopOption);
            Assert.Equal(2, invertedToken.SkipOption);
            Assert.False(invertedToken.CountQueryOption);
            Assert.Equal(3, invertedToken.LevelsOption);
            invertedToken.SearchOption.ShouldBeStringLiteralToken("searchme");
            Assert.Empty(invertedToken.SelectOption.SelectTerms);
            Assert.Empty(invertedToken.ExpandOption.ExpandTerms);
        }

        [Fact]
        public void AddTermsDoesNothingForIdenticalTrees()
        {
            // Arrange: $expand=1($expand=2;)
            ExpandToken innerExpand = new ExpandToken(new ExpandTermToken[]
            {
                new ExpandTermToken(new NonSystemToken("2", null, null))
            });
            ExpandTermToken outerExpandToken = new ExpandTermToken(new NonSystemToken("1", null, null),
                null /*selectOption*/,
                innerExpand);

            // Act
            ExpandTermToken addedToken = ExpandTreeNormalizer.CombineTerms(outerExpandToken, outerExpandToken);

            // Assert
            Assert.NotNull(addedToken);
            addedToken.ShouldBeExpandTermToken("1", true);
            Assert.Single(addedToken.ExpandOption.ExpandTerms).ShouldBeExpandTermToken("2", true);
        }

        [Fact]
        public void AddTermsWorksForOneLevelBelow()
        {
            // Arrange: $expand=1($expand=2;), 1($expand=3;)
            ExpandTermToken innerExpandTerm1 = new ExpandTermToken(new NonSystemToken("2", null, null));
            ExpandToken innerExpand1 = new ExpandToken(new ExpandTermToken[] { innerExpandTerm1 });
            ExpandTermToken outerToken1 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                              null /*selectOption*/,
                                                              innerExpand1);
            ExpandTermToken innerExpandTerm2 = new ExpandTermToken(new NonSystemToken("3", null, null));
            ExpandToken innerExpand2 = new ExpandToken(new ExpandTermToken[] { innerExpandTerm2 });
            ExpandTermToken outerToken2 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                              null /*selectOption*/,
                                                              innerExpand2);

            // Act
            ExpandTermToken addedToken = ExpandTreeNormalizer.CombineTerms(outerToken1, outerToken2);

            // Assert
            addedToken.ShouldBeExpandTermToken("1", true);
            Assert.Equal(2, addedToken.ExpandOption.ExpandTerms.Count());
            Assert.Contains(innerExpandTerm2, addedToken.ExpandOption.ExpandTerms);
            Assert.Contains(innerExpandTerm1, addedToken.ExpandOption.ExpandTerms);
        }

        [Fact]
        public void AddTermsWorksAtDeepLevel()
        {
            // Arrange: $expand=1($expand=2($expand=3;);), 1($expand=2($expand=0;);)
            ExpandTermToken innerInnerExpandTerm1 = new ExpandTermToken(new NonSystemToken("3", null, null));
            ExpandTermToken innerExpandTerm1 = new ExpandTermToken(new NonSystemToken("2", null, null),
                                                                   null /*selectOption*/,
                                                                   new ExpandToken(new ExpandTermToken[] { innerInnerExpandTerm1 }));
            ExpandTermToken outerExpandTerm1 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                                   null /*selectOption*/,
                                                                   new ExpandToken(new ExpandTermToken[] { innerExpandTerm1 }));

            ExpandTermToken innerInnerExpandTerm2 = new ExpandTermToken(new NonSystemToken("0", null, null));
            ExpandTermToken innerExpandTerm2 = new ExpandTermToken(new NonSystemToken("2", null, null),
                                                                   null /*selectOption*/,
                                                                   new ExpandToken(new ExpandTermToken[] { innerInnerExpandTerm2 }));
            ExpandTermToken outerExpandTerm2 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                                   null /*selectOption*/,
                                                                    new ExpandToken(new ExpandTermToken[] { innerExpandTerm2 }));

            // Act
            ExpandTermToken addedToken = ExpandTreeNormalizer.CombineTerms(outerExpandTerm1, outerExpandTerm2);

            // Assert
            addedToken.ShouldBeExpandTermToken("1", true);
            ExpandTermToken expandTerms = Assert.Single(addedToken.ExpandOption.ExpandTerms).ShouldBeExpandTermToken("2", true);
            Assert.Contains(innerInnerExpandTerm1, expandTerms.ExpandOption.ExpandTerms);
            Assert.Contains(innerInnerExpandTerm2, expandTerms.ExpandOption.ExpandTerms);
        }

        [Fact]
        public void AddTermsWorksForNestedMultipleTerms()
        {
            // Arrange: $expand=1($expand=2($expand=5;),4;), 1($expand=2($expand=0;);)
            ExpandTermToken innerExpandTerm1 = new ExpandTermToken(new NonSystemToken("2", null, null),
                                                       null /*selectOption*/,
                                                       new ExpandToken(new ExpandTermToken[] { new ExpandTermToken(new NonSystemToken("5", null, null)) }));
            ExpandTermToken innerExpandTerm2 = new ExpandTermToken(new NonSystemToken("4", null, null));
            ExpandTermToken outerExpandTerm1 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                                   null /*selectOption*/,
                                                                   new ExpandToken(new ExpandTermToken[] { innerExpandTerm1, innerExpandTerm2 }));

            ExpandTermToken innerExpandTerm3 = new ExpandTermToken(new NonSystemToken("2", null, null),
                                                                   null /*selectOption*/,
                                                                   new ExpandToken(new ExpandTermToken[] { new ExpandTermToken(new NonSystemToken("0", null, null)) }));
            ExpandTermToken outerExpandTerm2 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                                   null /*selectOption*/,
                                                                   new ExpandToken(new ExpandTermToken[] { innerExpandTerm3 }));

            // Act
            ExpandTermToken addedToken = ExpandTreeNormalizer.CombineTerms(outerExpandTerm1, outerExpandTerm2);

            // Assert
            addedToken.ShouldBeExpandTermToken("1", true);
            Assert.Contains(innerExpandTerm2, addedToken.ExpandOption.ExpandTerms);

            ExpandTermToken twoToken = addedToken.ExpandOption.ExpandTerms.FirstOrDefault(x => x.PathToNavigationProp.Identifier == "2");
            twoToken.ShouldBeExpandTermToken("2", true);

            ExpandTermToken fiveToken = twoToken.ExpandOption.ExpandTerms.FirstOrDefault(x => x.PathToNavigationProp.Identifier == "5");
            fiveToken.ShouldBeExpandTermToken("5", true);

            ExpandTermToken zeroToken = twoToken.ExpandOption.ExpandTerms.FirstOrDefault(x => x.PathToNavigationProp.Identifier == "0");
            zeroToken.ShouldBeExpandTermToken("0", true);
        }

        [Fact]
        public void CombineChildNodesWorksForTwoEmptyNodes()
        {
            // Arrange: $expand=1
            ExpandTermToken expandTerm = new ExpandTermToken(new NonSystemToken("1", null, null));

            // Act
            IEnumerable<SelectExpandTermToken> combinedChildren = ExpandTreeNormalizer.CombineChildNodes(expandTerm, expandTerm);

            // Assert
            Assert.Empty(combinedChildren);
        }

        [Fact]
        public void CombineChildNodesWorksForSingleEmptyNode()
        {
            // Arrange: $expand=1($expand=2;), 1
            ExpandToken innerExpand = new ExpandToken(new ExpandTermToken[] { new ExpandTermToken(new NonSystemToken("2", null, null)) });
            ExpandTermToken outerExpandTerm1 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                                   null /*selectOption*/,
                                                                   innerExpand);
            ExpandTermToken outerExpandTerm2 = new ExpandTermToken(new NonSystemToken("1", null, null));

            // Act
            IEnumerable<SelectExpandTermToken> combinedChildren = ExpandTreeNormalizer.CombineChildNodes(outerExpandTerm1, outerExpandTerm2);

            // Assert
            Assert.Single(combinedChildren).ShouldBeExpandTermToken("2", false);
        }

        [Fact]
        public void CombineChildNodesWorksForTwoPopulatedNodes()
        {
            // Arrange: $expand=1($expand=2), 1($expand=3)
            ExpandTermToken innerExpandTerm1 = new ExpandTermToken(new NonSystemToken("2", null, null));
            ExpandToken innerExpand1 = new ExpandToken(new ExpandTermToken[] { innerExpandTerm1 });
            ExpandTermToken outerExpandTerm1 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                                   null /*selectOption*/,
                                                                   innerExpand1);
            ExpandTermToken innerExpandTerm2 = new ExpandTermToken(new NonSystemToken("3", null, null));
            ExpandToken innerExpand2 = new ExpandToken(new ExpandTermToken[] { innerExpandTerm2 });
            ExpandTermToken outerExpandTerm2 = new ExpandTermToken(new NonSystemToken("1", null, null),
                                                                   null /*selectOption*/,
                                                                   innerExpand2);

            // Act
            IEnumerable<SelectExpandTermToken> combinedChildren = ExpandTreeNormalizer.CombineChildNodes(outerExpandTerm1, outerExpandTerm2);

            // Assert
            Assert.Contains(innerExpandTerm1, combinedChildren);
            Assert.Contains(innerExpandTerm2, combinedChildren);
        }
    }
}
