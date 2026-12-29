//---------------------------------------------------------------------
// <copyright file="SegmentArgumentParserTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using Microsoft.OData.Edm;
using Microsoft.OData.UriParser;
using Xunit;

namespace Microsoft.OData.Tests.UriParser.Parsers
{
    /// <summary>
    /// Unit tests for the SegmentArgumentParser class.
    /// </summary>
    public class SegmentArgumentParserTests
    {
        private readonly IEdmModel model;

        public SegmentArgumentParserTests()
        {
            this.model = HardCodedTestModel.TestModel;
        }

        [Fact]
        public void AddNamedValueDoesNotOverrideCurrentValueIfPresent()
        {
            SegmentArgumentParser key;
            SegmentArgumentParser.TryParseKeysFromUri(this.model, "ID=0", out key, false);
            key.AddNamedValue("ID", "10");
            Assert.Contains("ID", key.NamedValues.Keys);
            Assert.Contains("0", key.NamedValues.Values);
        }

        [Fact]
        public void AddNamedValueAddsNewValueIfNotPresent()
        {
            SegmentArgumentParser key;
            SegmentArgumentParser.TryParseKeysFromUri(this.model, "ID=0", out key, false);
            key.AddNamedValue("ID1", "10");

            Assert.Contains("ID", key.NamedValues.Keys);
            Assert.Contains("0", key.NamedValues.Values);

            Assert.Contains("ID1", key.NamedValues.Keys);
            Assert.Contains("10", key.NamedValues.Values);
        }

        [Fact]
        public void AddNamedValueCreatesNewDictionaryIfNull()
        {
            SegmentArgumentParser key;
            SegmentArgumentParser.TryParseKeysFromUri(this.model, "", out key, false);
            key.AddNamedValue("ID", "10");
            Assert.Contains("ID", key.NamedValues.Keys);
            Assert.Contains("10", key.NamedValues.Values);
        }

        [Fact]
        public void TestTemplateKeyParsing()
        {
            SegmentArgumentParser key;
            var result = SegmentArgumentParser.TryParseKeysFromUri(this.model, "ID={K0}", out key, true);
            Assert.True(result);
            Assert.Contains("ID", key.NamedValues.Keys);
            Assert.Contains("{K0}", key.NamedValues.Values);
        }

        [Fact]
        public void TestTemplateKeyParsingWithTemplateParsingDisabled()
        {
            SegmentArgumentParser key;
            var result = SegmentArgumentParser.TryParseKeysFromUri(this.model, "ID={K0}", out key, false);
            Assert.False(result);
        }

        [Theory]
        [InlineData("@")]
        [InlineData("@id")]
        [InlineData("@@id")]
        [InlineData("@id with spaces")]
        [InlineData("@id/child")]
        public void KeyAsSegmentConvertsAtSignToStringInsteadOfAlias(string text)
        {
            var type = new EdmEntityType("Tests", "User");
            type.AddKeys(type.AddStructuralProperty("ID", EdmPrimitiveTypeKind.String, false));
            var parser = SegmentArgumentParser.FromSegment(text, false);

            Assert.True(parser.TryConvertValues(type, out var keys, new ODataUriResolver()));

            var key = Assert.Single(keys);
            Assert.Equal("ID", key.Key);
            Assert.Equal(text, Assert.IsType<string>(key.Value));
        }

        [Theory]
        [InlineData("@id")]
        [InlineData("ID=@id")]
        public void ParenthesizedKeyStillCreatesTypedParameterAlias(string text)
        {
            var type = new EdmEntityType("Tests", "User");
            var property = type.AddStructuralProperty("ID", EdmPrimitiveTypeKind.String, false);
            type.AddKeys(property);
            Assert.True(SegmentArgumentParser.TryParseKeysFromUri(this.model, text, out var parser, false));

            Assert.True(parser.TryConvertValues(type, out var keys, new ODataUriResolver()));

            var key = Assert.Single(keys);
            Assert.Equal("ID", key.Key);
            var alias = Assert.IsType<FunctionParameterAliasToken>(key.Value);
            Assert.Equal("@id", alias.Alias);
            Assert.Same(property.Type, alias.ExpectedParameterType);
        }
    }
}
