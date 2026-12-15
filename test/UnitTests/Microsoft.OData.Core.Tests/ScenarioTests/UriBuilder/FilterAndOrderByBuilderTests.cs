//---------------------------------------------------------------------
// <copyright file="FilterAndOrderByBuilderTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Diagnostics;
using System.Linq;
using Microsoft.OData.Edm;
using Microsoft.OData.Tests.UriParser;
using Microsoft.OData.UriParser;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.OData.Tests.ScenarioTests.UriBuilder
{
    public class FilterAndOrderByBuilderTests : UriBuilderTestBase
    {
        private readonly ITestOutputHelper output;

        public FilterAndOrderByBuilderTests(ITestOutputHelper output)
        {
            this.output = output;
        }

        [Theory]
        [InlineData(null, null)]
        [InlineData("Name", "Name")]
        [InlineData("Name asc", "Name")]
        [InlineData("Name desc", "Name desc")]
        [InlineData("Name desc,ID asc,Name,ID desc", "Name desc,ID,Name,ID desc")]
        [InlineData("Name,Name,Name", "Name,Name,Name")]
        [InlineData("Name asc,Name desc", "Name,Name desc")]
        [InlineData("ID add 1 desc,length(Name) asc,Name", "ID add 1 desc,length(Name),Name")]
        [InlineData("concat(Name,'a b''c') desc,ID", "concat(Name,'a b''c') desc,ID")]
        public void OrderBySerialization_PreservesClauseFormatting(string input, string expected)
        {
            var request = new Uri(ServiceRoot, "People" + (input == null ? "" : "?$orderby=" + Uri.EscapeDataString(input)));
            var parsed = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, request).ParseUri();

            Uri actual = parsed.BuildUri(ODataUrlKeyDelimiter.Parentheses);

            Assert.Equal(ServiceRoot + "People" + (expected == null ? "" : "?$orderby=" + Uri.EscapeDataString(expected)), actual.OriginalString);
            var reparsed = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, actual).ParseUri();
            var originalClause = parsed.OrderBy;
            var actualClause = reparsed.OrderBy;
            var translator = new NodeToStringBuilder();
            while (originalClause != null)
            {
                Assert.NotNull(actualClause);
                Assert.Equal(originalClause.Direction, actualClause.Direction);
                Assert.Equal(translator.TranslateNode(originalClause.Expression), translator.TranslateNode(actualClause.Expression));
                originalClause = originalClause.ThenBy;
                actualClause = actualClause.ThenBy;
            }

            Assert.Null(actualClause);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OrderBySerialization_PreservesUriStateAndEscaping(bool slash)
        {
            var delimiter = slash ? ODataUrlKeyDelimiter.Slash : ODataUrlKeyDelimiter.Parentheses;
            var parsed = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, new Uri(ServiceRoot, "People(1)?$orderby=Name%20desc,ID,Name")).ParseUri();
            var saved = parsed.OrderBy;
            string path = ServiceRoot + (slash ? "People/1" : "People(1)");

            parsed.OrderBy = null;
            Assert.Equal(path, parsed.BuildUri(delimiter).OriginalString);
            parsed.OrderBy = saved.ThenBy.ThenBy;
            Assert.Equal(path + "?$orderby=Name", parsed.BuildUri(delimiter).OriginalString);
            parsed.OrderBy = saved;
            Assert.Equal(path + "?$orderby=" + Uri.EscapeDataString("Name desc,ID,Name"), parsed.BuildUri(delimiter).OriginalString);
            parsed.OrderBy = null;
            Assert.Equal(path, parsed.BuildUri(delimiter).OriginalString);
            parsed.OrderBy = saved;
            var reparsed = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, parsed.BuildUri(delimiter)) { UrlKeyDelimiter = delimiter }.ParseUri();
            Assert.Equal(OrderByDirection.Descending, reparsed.OrderBy.Direction);
            Assert.Equal("ID", Assert.IsType<SingleValuePropertyAccessNode>(reparsed.OrderBy.ThenBy.Expression).Property.Name);
            Assert.Null(reparsed.OrderBy.ThenBy.ThenBy.ThenBy);
        }

        [Theory]
        [InlineData("Name,")]
        [InlineData("Name sideways")]
        public void OrderBySerialization_PreservesInvalidInputErrors(string input)
        {
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, new Uri(ServiceRoot, "People?$orderby=" + Uri.EscapeDataString(input)));
            Assert.Throws<ODataException>(() => parser.ParseUri());
        }

        [Theory]
        [InlineData(null)]
        [InlineData("Name")]
        [InlineData("Name desc")]
        public void OrderBySerialization_RecordsShallowAllocation(string input)
        {
            string expected = ServiceRoot + "People" + (input == null ? "" : "?$orderby=" + Uri.EscapeDataString(input));
            var parsed = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, new Uri(expected)).ParseUri();
            for (int iteration = 0; iteration < 4; iteration++)
            {
                Assert.Equal(expected, parsed.BuildUri(ODataUrlKeyDelimiter.Parentheses).OriginalString);
            }

            for (int iteration = 0; iteration < 4; iteration++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                Uri actual = parsed.BuildUri(ODataUrlKeyDelimiter.Parentheses);
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

                Assert.Equal(expected, actual.OriginalString);
                this.output.WriteLine($"Input={input ?? "(absent)"}; allocated={allocated}; elapsedTicks={elapsed}; frequency={Stopwatch.Frequency}; operation=BuildUri");
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(32)]
        [InlineData(128)]
        [InlineData(256)]
        public void OrderBySerialization_UsesLinearAllocation(int count)
        {
            string expected = string.Join(",", Enumerable.Repeat("Name", count));
            var clause = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, new Uri(ServiceRoot, "People?$orderby=" + expected)).ParseOrderBy();
            var translator = new NodeToStringBuilder();
            for (int iteration = 0; iteration < 4; iteration++)
            {
                Assert.Equal(expected, translator.TranslateOrderByClause(clause));
            }

            long maximumAllocation = expected.Length * 32L + 32768;
            for (int iteration = 0; iteration < 4; iteration++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                string actual = translator.TranslateOrderByClause(clause);
                long elapsed = Stopwatch.GetTimestamp() - start;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

                Assert.Equal(expected, actual);
                this.output.WriteLine($"Clauses={count}; allocated={allocated}; elapsedTicks={elapsed}; frequency={Stopwatch.Frequency}; ceiling={maximumAllocation}");
                Assert.True(allocated <= maximumAllocation, $"Expected output-proportional allocation for {count} clauses; observed {allocated} bytes with ceiling {maximumAllocation}.");
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OrderBySerialization_RetainsSingleClauseAllocationBound(bool descending)
        {
            string expected = descending ? "Name desc" : "Name";
            var clause = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, new Uri(ServiceRoot, "People?$orderby=" + Uri.EscapeDataString(expected))).ParseOrderBy();
            var translator = new NodeToStringBuilder();
            for (int i = 0; i < 32; i++)
            {
                translator.TranslateOrderByClause(clause);
            }

            string actual = null;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                actual = translator.TranslateOrderByClause(clause);
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(expected, actual);
            Assert.True(allocated <= (descending ? 88L : 0L) * 100, $"Allocated {allocated / 100} bytes per single-clause translation.");
        }

        [Fact]
        public void OrderBySerialization_PreservesLargeChainAcrossRepeatedTranslations()
        {
            const int count = 8192;
            var template = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, new Uri(ServiceRoot, "People?$orderby=Name")).ParseOrderBy();
            OrderByClause clause = null;
            for (int i = count - 1; i >= 0; i--)
            {
                clause = new OrderByClause(clause, template.Expression, i % 2 == 0 ? OrderByDirection.Ascending : OrderByDirection.Descending, template.RangeVariable);
            }

            string expected = string.Join(",", Enumerable.Range(0, count).Select(i => i % 2 == 0 ? "Name" : "Name desc"));
            var translator = new NodeToStringBuilder();
            Assert.Equal(expected, translator.TranslateOrderByClause(clause));
            Assert.Equal(expected, translator.TranslateOrderByClause(clause));
            int position = 0;
            for (OrderByClause current = clause; current != null; current = current.ThenBy)
            {
                Assert.Same(template.Expression, current.Expression);
                Assert.Same(template.RangeVariable, current.RangeVariable);
                Assert.Equal(position++ % 2 == 0 ? OrderByDirection.Ascending : OrderByDirection.Descending, current.Direction);
            }

            Assert.Equal(count, position);
        }

        [Fact]
        public void OrderBySerialization_PropagatesParameterFailureAndAllowsReexecution()
        {
            var valid = new ODataUriParser(HardCodedTestModel.TestModel, ServiceRoot, new Uri(ServiceRoot, "People?$orderby=Name,ID desc")).ParseOrderBy();
            var failure = new InvalidOperationException("Parameter enumeration stopped.");
            var parameters = Enumerable.Range(0, 2).Select(i => i == 0 ? (QueryNode)new ConstantNode("first") : throw failure);
            var expression = new SingleValueFunctionCallNode("concat", parameters, EdmCoreModel.Instance.GetString(true));
            var tail = new OrderByClause(null, expression, OrderByDirection.Ascending, valid.RangeVariable);
            var input = new OrderByClause(tail, valid.Expression, OrderByDirection.Descending, valid.RangeVariable);
            var translator = new NodeToStringBuilder();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => translator.TranslateOrderByClause(input)));
                Assert.Same(tail, input.ThenBy);
                Assert.Same(expression, tail.Expression);
                Assert.Null(tail.ThenBy);
                Assert.Equal("Name,ID desc", translator.TranslateOrderByClause(valid));
            }
        }

        #region test $filter
        [Fact]
        public void BuildFilterEnum()
        {
            Uri queryUri = new Uri("http://gobbledygook/Pet2Set?$filter=Shape eq 'Rectangle'");
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(queryUri, actualUri,new UriComparer<Uri>());
        }

        [Fact]
        public void FilterUsingNonDefinedEnumMemberThrows()
        {
            Uri queryUri = new Uri("http://gobbledygook/Pet2Set?$filter=Shape eq 'NonDefinedShape'");

            // Use default ODataUriResolver
            ODataException exception1 = Assert.Throws<ODataException>(
                () => UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings));

            // Use StringAsEnumResolver
            ODataException exception2 = Assert.Throws<ODataException>(
                () => UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings, new StringAsEnumResolver { EnableCaseInsensitive = true }));

            Assert.Equal("The string 'NonDefinedShape' is not a valid enumeration type constant.", exception1.Message);
            Assert.Equal(exception1.Message, exception2.Message);
        }

        [Fact]
        public void BuildFilterUsingEnumInInOperator()
        {
            Uri queryUri = new Uri("http://gobbledygook/Pet2Set?$filter=Shape in ('Rectangle', 'Triangle')");
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet2Set?$filter=Shape in %28%27Rectangle%27%2C %27Triangle%27%29"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterUsingNonDefinedEnumInInOperatorThrows()
        {
            Uri queryUri = new Uri("http://gobbledygook/Pet2Set?$filter=Shape in ('NonDefinedShape', 'Triangle')");

            // Use default ODataUriResolver
            ODataException exception1 = Assert.Throws<ODataException>(
                () => UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings));

            // Use StringAsEnumResolver
            ODataException exception2 = Assert.Throws<ODataException>(
                () => UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings, new StringAsEnumResolver { EnableCaseInsensitive = true }));

            Assert.Equal("The string ''NonDefinedShape'' is not a valid enumeration type constant.", exception1.Message);
            Assert.Equal(exception1.Message, exception2.Message);
        }

        [Fact]
        public void BuildFilterLongValuesWithOptionalSuffix()
        {
            // filter is a binaryOperatorNode and its right is a int value
            Uri queryUri = new Uri("People?$filter=ID eq 123", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID eq 123"), actualUri);

            // filter is a binaryOperatorNode and its right is a long value
            queryUri = new Uri("People?$filter=ID eq 123L", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID eq 123L"), actualUri);

            // // filter is a binaryOperatorNode and its right is NaN
            queryUri = new Uri("People?$filter=ID eq NaN", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID eq NaN"), actualUri);

            // filter is a binaryOperatorNode and its right is also a binaryOperatorNode
            queryUri = new Uri("People?$filter=ID add 123 eq 123", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID add 123 eq 123"), actualUri);

            // filter is a binaryOperatorNode and its right is also a binaryOperatorNode whose left value
            queryUri = new Uri("People?$filter=ID add 123L eq 123", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID add 123L eq 123"), actualUri);
        }

        [Fact]
        public void BuildFilterLongValuesNeedPromotion()
        {
            // $filter is a binaryOperatorNode and its right is Float value
            Uri queryUri = new Uri("People?$filter=ID eq 1F", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID eq 1F"), actualUri);

            // $filter is a binaryOperatorNode and its right is Double value
            queryUri = new Uri("People?$filter=ID eq 1D", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID eq 1D"), actualUri);

            // $filter is a binaryOperatorNode and its right is Decimal value
            queryUri = new Uri("People?$filter=ID eq 1M", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID eq 1M"), actualUri);
        }

        [Fact]
        public void BuildFilterINFNaNWithoutSuffix()
        {
            Uri queryUri = new Uri("People?$filter=ID gt INFF", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID gt INFF"), actualUri);

            queryUri = new Uri("People?$filter=ID add INFF eq INFF", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID add INFF eq INFF"), actualUri);

            queryUri = new Uri("People?$filter=ID gt -INFF", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID gt -INFF"), actualUri);

            queryUri = new Uri("People?$filter=ID eq NaNF", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID eq NaNF"), actualUri);

            queryUri = new Uri("Pet1Set?$filter=SingleID add INFF eq INFF", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet1Set?$filter=SingleID add INFF eq INFF"), actualUri);

            queryUri = new Uri("Pet1Set?$filter=DoubleID add INFF eq INFF", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet1Set?$filter=DoubleID add INFF eq INFF"), actualUri);
        }

        [Fact]
        public void ParseFilterWithBoolean()
        {
            Uri queryUri = new Uri("Pet5Set?$filter=ID eq true", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet5Set?$filter=ID eq true"), actualUri);

            queryUri = new Uri("Pet5Set?$filter=ID eq false", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet5Set?$filter=ID eq false"), actualUri);

            queryUri = new Uri("Pet5Set?$filter=ID eq not true", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet5Set?$filter=ID eq not true"), actualUri);

            queryUri = new Uri("Pet5Set?$filter=ID eq not false", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet5Set?$filter=ID eq not false"), actualUri);

            queryUri = new Uri("Pet5Set?$filter=ID and true eq false", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet5Set?$filter=ID and true eq false"), actualUri);
        }

        [Fact]
        public void BuildFilterNodeInComplexExpression()
        {
            Uri queryUri = new Uri("Pet1Set?$filter=(ID mul 1 add 1.01 sub 1.000000001) mul 2 ge 1", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);

            var uri = "http://gobbledygook/Pet1Set?$filter=(ID mul 1 add 1.01 sub 1.000000001) mul 2 ge 1";
            Assert.Equal(new Uri(uri), actualUri,new UriComparer<Uri>());

            uri = "http://gobbledygook/Pet1Set?$filter=(ID add 1 mul 1.000000000000001 sub 1.000000001) mul 2 ge 1";
            queryUri = new Uri("Pet1Set?$filter=(ID add 1 mul 1.000000000000001 sub 1.000000001) mul 2 ge 1", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri(uri), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterDoublePrecision()
        {
            Uri queryUri = new Uri("Pet1Set?$filter=DoubleID eq 1.0099999904632568", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet1Set?$filter=DoubleID eq 1.0099999904632568"), actualUri);
        }

        [Fact]
        public void BuildFilterSinglePrecision()
        {
            Uri queryUri = new Uri("Pet1Set?$filter=SingleID eq 1.0099999904632568", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet1Set?$filter=SingleID eq 1.0099999904632568"), actualUri);
        }

        [Fact]
        public void ParseFilterWithEntitySetShouldBeAbleToDetermineSets()
        {
            Uri queryUri = new Uri("People?$filter=MyDog%2FColor%20eq%20%27Brown%27", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyDog%2FColor%20eq%20%27Brown%27"), actualUri);
        }

        [Fact]
        public void BuildFilterWithReplaceShouldWork()
        {
            Uri queryUri = new Uri("People?$filter=replace(Name%2C%20%27a%27%2C%20%27e%27)%20eq%20%27endrew%27", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            string expected = "http://gobbledygook/People?$filter=replace(Name%2C%27a%27%2C%27e%27)%20eq%20%27endrew%27";
            Assert.Equal(new Uri(expected), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithHasShouldWork()
        {
            Uri queryUri = new Uri("Pet2Set?$filter=PetColorPattern has Fully.Qualified.Namespace.ColorPattern'SolidYellow' eq true", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet2Set?$filter=PetColorPattern has Fully.Qualified.Namespace.ColorPattern'SolidYellow' eq true"), actualUri,new UriComparer<Uri>());
        }

        [Fact]
        public void MultipleDeepLevelExpansionsAndSelectionsShouldWork()
        {
            Uri queryUri = new Uri("People?$filter=replace(Name%2C%20%27a%27%2C%20%27e%27)%20eq%20%27endrew%27", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=replace(Name%2C%27a%27%2C%27e%27)%20eq%20%27endrew%27"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithAnyOnStringCollectionProperty()
        {
            Uri queryUri = new Uri("People?$filter=MyAddress%2fMyNeighbors%2fany()", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyAddress%2FMyNeighbors%2Fany()"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithDuration()
        {
            Uri queryUri = new Uri("People?$filter=duration'PT0H0M15S' eq duration'P1DT0H0M30S'", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=duration'PT0H0M15S' eq duration'P1DT0H0M30S'"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void NullValueInCanonicalFunction()
        {
            Uri queryUri = new Uri("People?$filter=day(null)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            string uri = "http://gobbledygook/People?$filter=day(null)";
            Assert.Equal(new Uri(uri), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithIsOfFunctionWorksWithSingleQuotesOnType()
        {
            Uri queryUri = new Uri("People?$filter=isof(Shoe%2C%20%27Edm.String%27)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=isof(Shoe%2C%27Edm.String%27)"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithCastFunctionWithNoSingleQuotesOnType()
        {
            Uri queryUri = new Uri("People?$filter=cast(Shoe%2C%20Edm.String)%20eq%20%27blue%27", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=cast(Shoe%2CEdm.String)%20eq%20%27blue%27"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithCastFunctionWorksForEnum()
        {
            Uri queryUri = new Uri("People?$filter=cast(Shoe%2C%20Fully.Qualified.Namespace.ColorPattern)%20eq%20Fully.Qualified.Namespace.ColorPattern%27blue%27", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=cast(Shoe%2CFully.Qualified.Namespace.ColorPattern)%20eq%20Fully.Qualified.Namespace.ColorPattern%27blue%27"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void CastFunctionWorksForCastFromNullToEnum()
        {
            Uri queryUri = new Uri("People?$filter=cast(null%2C%20Fully.Qualified.Namespace.ColorPattern)%20eq%20Fully.Qualified.Namespace.ColorPattern%27blue%27", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=cast(null%2CFully.Qualified.Namespace.ColorPattern)%20eq%20Fully.Qualified.Namespace.ColorPattern%27blue%27"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void CastFunctionProducesAnEntityType()
        {
            Uri queryUri = new Uri("People?$filter=cast(MyDog%2C%20%27Fully.Qualified.Namespace.Dog%27)%2FColor%20eq%20%27blue%27", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=cast(MyDog%2C%27Fully.Qualified.Namespace.Dog%27)%2FColor%20eq%20%27blue%27"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithOpenPropertyInsideAny()
        {
            Uri queryUri = new Uri("People?$filter=MyPaintings%2Fany(p%3Ap%2FOpenProperty)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyPaintings%2Fany(p%3Ap%2FOpenProperty)"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithOpenPropertyInsideAnyAndOr()
        {
            Uri queryUri = new Uri("People?$filter=MyPaintings%2Fany(p%3Ap%2FOpenProperty) and (ID eq 1 or ID eq 2)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyPaintings%2Fany(p%3Ap%2FOpenProperty) and (ID eq 1 or ID eq 2)"), actualUri,new UriComparer<Uri>());

        }

        [Fact]
        public void BuildFilterWithControlCharactersShouldBeIgnored()
        {
            Uri queryUri = new Uri("People?$filter=length(Name) \neq 30", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=length(Name) eq 30"), actualUri, new UriComparer<Uri>());

            queryUri = new Uri("People?$filter=length(Name) \req 30", UriKind.Relative);
            actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=length(Name) eq 30"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void ActionIsTreatedAsOpenProperty()
        {
            Uri queryUri = new Uri("Paintings?$filter=Restore", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Paintings?$filter=Restore"), actualUri);
        }

        [Fact]
        public void BuildFilterWithLongFunctionChain()
        {
            Uri queryUri = new Uri("People?$filter=Fully.Qualified.Namespace.AllMyFriendsDogs()%2FFully.Qualified.Namespace.OwnerOfFastestDog()%2FMyDog%2FMyPeople%2FFully.Qualified.Namespace.AllHaveDog(inOffice%3Dtrue)%20eq%20true", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=Fully.Qualified.Namespace.AllMyFriendsDogs()%2FFully.Qualified.Namespace.OwnerOfFastestDog()%2FMyDog%2FMyPeople%2FFully.Qualified.Namespace.AllHaveDog(inOffice%3Dtrue)%20eq%20true"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void FunctionWithoutBindingParameterShouldWorkInFilter()
        {
            Uri queryUri = new Uri("People?$filter=Fully.Qualified.Namespace.FindMyOwner(dogsName%3D%27fido%27)%2FName%20eq%20%27Bob%27", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=Fully.Qualified.Namespace.FindMyOwner(dogsName%3D%27fido%27)%2FName%20eq%20%27Bob%27"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithBinaryOperatorBetweenUInt16AndPrimitive()
        {
            Uri queryUri = new Uri("People?$filter=FavoriteNumber eq " + UInt16.MaxValue, UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=FavoriteNumber eq " + UInt16.MaxValue), actualUri);
        }

        [Fact]
        public void BuildFilterWithBinaryOperatorBetweenUInt32AndPrimitive()
        {
            Uri queryUri = new Uri("People?$filter=FavoriteNumber eq " + UInt32.MaxValue, UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=FavoriteNumber eq " + UInt32.MaxValue), actualUri);
        }

        [Fact]
        public void BuildFilterWithBinaryOperatorBetweenUInt64AndPrimitive()
        {
            Uri queryUri = new Uri("People?$filter=LifeTime ne " + UInt64.MaxValue, UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=LifeTime ne " + UInt64.MaxValue), actualUri);
        }

        [Fact]
        public void BuildFilterWithBinaryOperatorBetweenPrimitiveAndUInt()
        {
            Uri queryUri = new Uri("People?$filter=123 ne StockQuantity", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=123 ne StockQuantity"), actualUri);
        }

        [Fact]
        public void BuildFilterWithBinaryOperatorBetweenUInts()
        {
            Uri queryUri = new Uri("People?$filter=FavoriteNumber eq StockQuantity", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=FavoriteNumber eq StockQuantity"), actualUri);
        }

        [Fact]
        public void BuildFilterWithBinaryOperatorAddBetweenPrimitiveAndUInt()
        {
            Uri queryUri = new Uri("People?$filter=123 add StockQuantity eq 1", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=123 add StockQuantity eq 1"), actualUri);
        }

        [Fact]
        public void BuildFilterWithBinaryOperatorAddBetweenUInts()
        {
            Uri queryUri = new Uri("People?$filter=FavoriteNumber add StockQuantity eq 1", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=FavoriteNumber add StockQuantity eq 1"), actualUri);
        }

        [Fact]
        public void BuildFilterWithDate()
        {
            Uri queryUri = new Uri("People?$filter=MyDate%20gt%201997-02-04", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Uri expectedUri = new Uri("http://gobbledygook/People?$filter=MyDate%20gt%201997-02-04");
            Assert.Equal(expectedUri, actualUri);
        }

        [Fact]
        public void BuildFilterWithDatetimeOffset()
        {
            Uri queryUri = new Uri("People?$filter=Birthdate%20gt%201997-02-04%2B11%3A00", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Uri expectedUri = new Uri("http://gobbledygook/People?$filter=Birthdate%20gt%201997-02-04%2B11%3A00");
            Assert.Equal(expectedUri, actualUri);
        }

        [Fact]
        public void BuildFilterWithTimeOfDay()
        {
            Uri queryUri = new Uri("People?$filter=MyTimeOfDay%20gt%2019%3A4%3A50.123", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Uri expectedUri = new Uri("http://gobbledygook/People?$filter=MyTimeOfDay%20gt%2019%3A4%3A50.123");
            Assert.Equal(expectedUri, actualUri);
        }

        [Fact]
        public void BuildFilterOnTypeDefinitionProperty()
        {
            Uri queryUri = new Uri("People?$filter=FirstName ne 'Bob'", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=FirstName ne 'Bob'"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithAnyHasNoParameters()
        {
            Uri queryUri = new Uri("People?$filter=MyAddress/MyNeighbors/any()", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyAddress%2FMyNeighbors%2Fany()"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithAnyHasConstBoolValueParameters()
        {
            Uri queryUri = new Uri("People?$filter=MyPaintings%2Fany(a%3A%20true)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyPaintings%2Fany(a%3Atrue)"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithAnyHasParameters()
        {
            Uri queryUri = new Uri("People?$filter=MyPaintings/any(a:a/OpenProperty)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyPaintings%2Fany(a%3Aa%2FOpenProperty)"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithAnyHasExpressionParameters()
        {
            Uri queryUri = new Uri("People?$filter=MyPaintings/any(a:a/OpenProperty eq 1)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyPaintings%2Fany(a%3Aa%2FOpenProperty%20eq%201)"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithInOperatorUsingProperties()
        {
            Uri queryUri = new Uri("People?$filter=ID in RelatedIDs", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID%20in%20RelatedIDs"), actualUri);
        }

        [Fact]
        public void BuildFilterWithInOperatorUsingCollectionConstant()
        {
            Uri queryUri = new Uri("People?$filter=ID in (1,2,3)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            string uri = "http://gobbledygook/People?$filter=ID%20in%20(1%2C2%2C3)";
            Assert.Equal(new Uri(uri), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithInOperatorUsingBracketedCollectionConstant()
        {
            Uri queryUri = new Uri("People?$filter=ID in [1,2,3]", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=ID%20in%20[1%2C2%2C3]"), actualUri, new UriComparer<Uri>());
        }

        [Theory]
        [InlineData("People?$filter=Name in ('')", "http://gobbledygook/People?$filter=Name%20in%20(%27%27)")]
        [InlineData("People?$filter=Name in ['']", "http://gobbledygook/People?$filter=Name%20in%20[%27%27]")]
        public void BuildFilterWithInOperatorUsingCollectionWithEmptyString(string filterQuery, string expectedQuery)
        {
            Uri queryUri = new Uri(filterQuery, UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri(expectedQuery), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildFilterWithInOperatorUsingSingleConstant()
        {
            Uri queryUri = new Uri("People?$filter=1 in RelatedIDs", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=1%20in%20RelatedIDs"), actualUri);
        }

        [Fact]
        public void BuildFilterWithDollarItInFunctionCall()
        {
            Uri queryUri = new Uri("People(1)/RelatedSSNs?$filter=endswith($it,'xyz')", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People(1)/RelatedSSNs?$filter=endswith%28%24it%2C%27xyz%27%29"), actualUri);
        }

        [Fact]
        public void BuildFilterWithManyBinaryOperator()
        {
            Uri queryUri = new Uri("People?$filter=(ID eq 1 or ID eq 2 or ID eq 3) and (ID eq 4 or ID eq 5)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=%28ID eq 1 or ID eq 2 or ID eq 3%29 and %28ID eq 4 or ID eq 5%29"), actualUri);
        }

        [Fact]
        public void BuildFilterWithDollarItInsideAny()
        {
            Uri queryUri = new Uri("People?$filter=MyPaintings%2Fany(p%3Ap%2FOpenProperty eq 1 or p%2FOpenProperty eq 2 and p%2FOpenProperty lt %24it%2FID and p%2FOpenProperty lt 1 add %24it%2FID)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$filter=MyPaintings%2Fany(p%3Ap%2FOpenProperty eq 1 or p%2FOpenProperty eq 2 and p%2FOpenProperty lt %24it%2FID and p%2FOpenProperty lt 1 add %24it%2FID)"), actualUri, new UriComparer<Uri>());
        }
        #endregion

        #region test $orderby
        [Fact]
        public void BuildOrderByWithEntitySetShouldBeAbleToDetermineSets()
        {
            Uri queryUri = new Uri("People?$orderby=MyDog%2FColor", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=MyDog%2FColor"), actualUri);
        }

        [Fact]
        public void BuildOrderByWithContainedEntitySetShouldBeAbleToDetermineSets()
        {
            Uri queryUri = new Uri("People?$orderby=MyContainedDog%2FColor", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=MyContainedDog%2FColor"), actualUri);
        }

        [Fact]
        public void BuildMultipleOrderBys()
        {
            Uri queryUri = new Uri("People?$orderby=Name%20asc%2C%20Shoe%20desc", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=Name%2CShoe%20desc"), actualUri);
        }

        [Fact]
        public void BuildEnumMultipleOrderBys()
        {
            Uri queryUri = new Uri("Pet2Set?$orderby=PetColorPattern%20asc%2C%20cast(PetColorPattern%2C%27Edm.String%27)%20desc%2C%20PetColorPattern%20has%20Fully.Qualified.Namespace.ColorPattern%27SolidYellow%27%20asc", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet2Set?$orderby=PetColorPattern%2Ccast(PetColorPattern%2C%27Edm.String%27)%20desc%2CPetColorPattern%20has%20Fully.Qualified.Namespace.ColorPattern%27SolidYellow%27"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildEnumPropertyOrderBy()
        {
            Uri queryUri = new Uri("Pet2Set?$orderby=PetColorPattern asc", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet2Set?$orderby=PetColorPattern"), actualUri);
        }

        [Fact]
        public void ParseEnumConstantOrderBy()
        {
            Uri queryUri = new Uri("Pet2Set?$orderby=Fully.Qualified.Namespace.ColorPattern'SolidYellow' asc", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Pet2Set?$orderby=Fully.Qualified.Namespace.ColorPattern'SolidYellow'"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildOrderbyWithDate()
        {
            Uri queryUri = new Uri("People?$orderby=MyDate", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=MyDate"), actualUri);
        }

        [Fact]
        public void BuildOrderbyWithTimeOfDay()
        {
            Uri queryUri = new Uri("People?$orderby=MyTimeOfDay", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=MyTimeOfDay"), actualUri);
        }

        [Fact]
        public void BuildOrderbyWithDatetimeOffset()
        {
            Uri queryUri = new Uri("People?$orderby=Birthdate", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=Birthdate"), actualUri);
        }

        [Fact]
        public void BuildOrderByWithExpression()
        {
            Uri queryUri = new Uri("People?$orderby=Shoe eq 'blue'", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=Shoe eq 'blue'"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void ActionsSucceedOnOpenTypeInOrderby()
        {
            Uri queryUri = new Uri("Paintings?$orderby=Restore asc", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Paintings?$orderby=Restore"), actualUri);
        }

        [Fact]
        public void FunctionCallWithGeometryAndNullParameterValuesShouldWorkInOrderBy()
        {
            Uri queryUri = new Uri("Paintings?$orderby=Fully.Qualified.Namespace.GetColorAtPosition(position%3Dgeometry%27SRID%3D0%3BPOINT(1%202)%27%2CincludeAlpha%3Dnull)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/Paintings?$orderby=Fully.Qualified.Namespace.GetColorAtPosition(position%3Dgeometry%27SRID%3D0%3BPOINT(1%202)%27%2CincludeAlpha%3Dnull)"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void OrderByTypeDefinitionProperty()
        {
            Uri queryUri = new Uri("People?$orderby=FirstName", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=FirstName"), actualUri);
        }

        [Fact]
        public void BuildOrderByWithInOperatorUsingProperties()
        {
            Uri queryUri = new Uri("People?$orderby=ID in RelatedIDs", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=ID%20in%20RelatedIDs"), actualUri);
        }

        [Fact]
        public void BuildOrderByWithInOperatorUsingCollectionConstant()
        {
            Uri queryUri = new Uri("People?$orderby=ID in (1,2,3)", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=ID%20in%20(1%2C2%2C3)"), actualUri, new UriComparer<Uri>());
        }

        [Fact]
        public void BuildOrderByWithInOperatorUsingSingleConstant()
        {
            Uri queryUri = new Uri("People?$orderby=1 in RelatedIDs", UriKind.Relative);
            Uri actualUri = UriBuilder(queryUri, ODataUrlKeyDelimiter.Parentheses, settings);
            Assert.Equal(new Uri("http://gobbledygook/People?$orderby=1%20in%20RelatedIDs"), actualUri);
        }
#endregion
    }
}
