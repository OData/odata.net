//---------------------------------------------------------------------
// <copyright file="CsdlReaderTests.AnnotationPath.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.IO;
using System.Linq;
using System.Xml;
using Microsoft.OData.Edm.Csdl;
using Microsoft.OData.Edm.Validation;
using Microsoft.OData.Edm.Vocabularies;
using Xunit;

namespace Microsoft.OData.Edm.Tests.Csdl
{
    public partial class CsdlReaderTests
    {
        [Theory]
        [InlineData("<AnnotationPath>@UI.LineItem</AnnotationPath>", "@UI.LineItem")]
        [InlineData("<AnnotationPath/>", "")]
        public void ParsingAnnotationPathElementInCollectionWorks(string expression, string expectedPath)
        {
            string csdl = $@"<edmx:Edmx Version=""4.0"" xmlns:edmx=""http://docs.oasis-open.org/odata/ns/edmx"">
  <edmx:DataServices>
    <Schema Namespace=""NS"" xmlns=""http://docs.oasis-open.org/odata/ns/edm"">
      <EntityType Name=""Customer"">
        <Key><PropertyRef Name=""Id""/></Key>
        <Property Name=""Id"" Type=""Edm.Int32""/>
      </EntityType>
      <Annotations Target=""NS.Customer"">
        <Annotation Term=""NS.Visualizations"">
          <Collection>
            {expression}
          </Collection>
        </Annotation>
      </Annotations>
    </Schema>
  </edmx:DataServices>
</edmx:Edmx>";

            using (XmlReader reader = XmlReader.Create(new StringReader(csdl)))
            {
                bool parsed = CsdlReader.TryParse(reader, out IEdmModel model, out var errors);

                Assert.True(parsed, string.Join("; ", errors.Select(e => e.ErrorMessage)));
                Assert.Empty(errors);
                IEdmVocabularyAnnotation annotation = Assert.Single(model.VocabularyAnnotations);
                var collection = Assert.IsAssignableFrom<IEdmCollectionExpression>(annotation.Value);
                var path = Assert.IsAssignableFrom<IEdmPathExpression>(Assert.Single(collection.Elements));
                Assert.Equal(EdmExpressionKind.AnnotationPath, path.ExpressionKind);
                Assert.Equal(expectedPath, path.Path);
            }
        }

        [Theory]
        [InlineData("String")]
        [InlineData("Path")]
        public void ParsingAnnotationPathElementWithChildFails(string childElement)
        {
            string csdl = $@"<edmx:Edmx Version=""4.0"" xmlns:edmx=""http://docs.oasis-open.org/odata/ns/edmx"">
  <edmx:DataServices>
    <Schema Namespace=""NS"" xmlns=""http://docs.oasis-open.org/odata/ns/edm"">
      <EntityType Name=""Customer"">
        <Key><PropertyRef Name=""Id""/></Key>
        <Property Name=""Id"" Type=""Edm.Int32""/>
      </EntityType>
      <Annotations Target=""NS.Customer"">
        <Annotation Term=""NS.Visualizations"">
          <Collection>
            <AnnotationPath><{childElement}>invalid</{childElement}></AnnotationPath>
          </Collection>
        </Annotation>
      </Annotations>
    </Schema>
  </edmx:DataServices>
</edmx:Edmx>";

            using (XmlReader reader = XmlReader.Create(new StringReader(csdl)))
            {
                bool parsed = CsdlReader.TryParse(reader, out IEdmModel model, out var errors);

                Assert.False(parsed);
                Assert.Null(model);
                EdmError error = Assert.Single(errors);
                Assert.Equal(EdmErrorCode.UnexpectedXmlElement, error.ErrorCode);
                Assert.Equal($"The schema element '{childElement}' was not expected in the given context.", error.ErrorMessage);
            }
        }

        [Fact]
        public void ParsingAnnotationPathElementsPreservesDuplicatesAndOrder()
        {
            const string csdl = @"<edmx:Edmx Version=""4.0"" xmlns:edmx=""http://docs.oasis-open.org/odata/ns/edmx"">
  <edmx:DataServices>
    <Schema Namespace=""NS"" xmlns=""http://docs.oasis-open.org/odata/ns/edm"">
      <EntityType Name=""Customer"">
        <Key><PropertyRef Name=""Id""/></Key>
        <Property Name=""Id"" Type=""Edm.Int32""/>
      </EntityType>
      <Annotations Target=""NS.Customer"">
        <Annotation Term=""NS.Visualizations"">
          <Collection>
            <AnnotationPath>@NS.First</AnnotationPath>
            <AnnotationPath>@NS.Second</AnnotationPath>
            <AnnotationPath>@NS.First</AnnotationPath>
          </Collection>
        </Annotation>
      </Annotations>
    </Schema>
  </edmx:DataServices>
</edmx:Edmx>";

            using (XmlReader reader = XmlReader.Create(new StringReader(csdl)))
            {
                bool parsed = CsdlReader.TryParse(reader, out IEdmModel model, out var errors);

                Assert.True(parsed, string.Join("; ", errors.Select(e => e.ErrorMessage)));
                Assert.Empty(errors);
                IEdmVocabularyAnnotation annotation = Assert.Single(model.VocabularyAnnotations);
                var collection = Assert.IsAssignableFrom<IEdmCollectionExpression>(annotation.Value);
                var paths = collection.Elements.Select(element => Assert.IsAssignableFrom<IEdmPathExpression>(element)).ToArray();
                Assert.All(paths, path => Assert.Equal(EdmExpressionKind.AnnotationPath, path.ExpressionKind));
                Assert.Equal(new[] { "@NS.First", "@NS.Second", "@NS.First" }, paths.Select(path => path.Path));
            }
        }
    }
}