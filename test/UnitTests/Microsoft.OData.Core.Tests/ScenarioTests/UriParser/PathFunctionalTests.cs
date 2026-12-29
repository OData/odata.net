//---------------------------------------------------------------------
// <copyright file="PathFunctionalTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.OData.Tests.ScenarioTests.UriBuilder;
using Microsoft.OData.Tests.UriParser;
using Microsoft.OData.UriParser;
using Microsoft.OData.Edm;
using Microsoft.Spatial;
using Xunit;
using Microsoft.OData.Core;

namespace Microsoft.OData.Tests.ScenarioTests.UriParser
{
    /// <summary>
    /// Test code for end-to-end parsing of the Path.
    /// TODO: add more tests for OperationImportSegment and OperationSegment
    /// </summary>
    public class PathFunctionalTests
    {
        [Fact]
        public void SimpleEntitySet()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs");
            path.LastSegment.ShouldBeEntitySetSegment(HardCodedTestModel.GetDogsSet());
            Assert.Same(HardCodedTestModel.GetDogsSet(), path.NavigationSource());
        }

        [Fact]
        public void SimpleKeySegmentWithDecimalKey()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Pet4Set(261210.08)");
            path.LastSegment.ShouldBeSimpleKeySegment((decimal)261210.08);
            Assert.Same(HardCodedTestModel.GetPet4Set(), path.NavigationSource());
        }

        [Fact]
        public void SimpleKeySegmentWithDecimalKeyWithSuffix()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Pet4Set(261210.08m)");
            path.LastSegment.ShouldBeSimpleKeySegment(261210.08m);
            Assert.Same(HardCodedTestModel.GetPet4Set(), path.NavigationSource());
        }

        [Fact]
        public void SimpleSingleton()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Boss");
            path.LastSegment.ShouldBeSingletonSegment(HardCodedTestModel.GetBossSingleton());
            Assert.Same(HardCodedTestModel.GetBossSingleton(), path.NavigationSource());
        }

        [Fact]
        public void SimpleServiceOperation()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetCoolPeople");
            Assert.Same(HardCodedTestModel.GetPeopleSet(),
                path.LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetCoolPeople()).EntitySet);
            Assert.Same(HardCodedTestModel.GetPeopleSet(), path.NavigationSource());
        }

        [Fact]
        public void SimpleNavigationPropertyLinkSegment()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(7)/MyDog/$ref");
            path.LastSegment.ShouldBeNavigationPropertyLinkSegment(HardCodedTestModel.GetPersonMyDogNavProp());
            Assert.Same(HardCodedTestModel.GetDogsSet(), path.NavigationSource());
        }

        [Fact]
        public void MultipleUnnamedKeysThrowsException()
        {
            Action parsePath = () => PathFunctionalTestsUtil.RunParsePath("People(7,8,9)");
            parsePath.Throws<ODataException>(SRResources.RequestUriProcessor_KeysMustBeNamed);
        }

        [Fact]
        public void SimpleActionImport()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("ResetAllData");
            var result = path.LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForResetAllData()).
                EntitySet;
            Assert.Null(result);
        }

        [Fact]
        public void VoidServiceOperationIsNotComposable()
        {
            Action parsePath = () => PathFunctionalTestsUtil.RunParsePath("GetNothing/foo");
            parsePath.Throws<ODataException>(Error.Format(SRResources.RequestUriProcessor_MustBeLeafSegment, "GetNothing"));
        }

        [Fact]
        public void VoidServiceOperationShouldAllowButIgnoreEmptyParens()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetNothing()");
            path.LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetVoidServiceOperation());
        }

        [Fact]
        public void PrimitiveServiceOperationIsComposable()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetSomeNumber/$value");
            Assert.IsType<OperationImportSegment>(path.FirstSegment);
            path.LastSegment.ShouldBeValueSegment();
        }

        [Fact]
        public void PrimitiveServiceOperationShouldAllowButIgnoreEmptyParens()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetSomeNumber()");
            Assert.IsType<OperationImportSegment>(path.LastSegment);
        }

        [Fact]
        public void PrimitiveServiceOperationThrowsRightErrorWhenFollowedByUnrecognizedSegment()
        {
            Action parsePath = () => PathFunctionalTestsUtil.RunParsePath("GetSomeNumber/foo");
            parsePath.Throws<ODataUnrecognizedPathException>(Error.Format(SRResources.RequestUriProcessor_ValueSegmentAfterScalarPropertySegment, "GetSomeNumber", "foo"));
        }

        [Fact]
        public void ComplexServiceOperationIsComposable()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetSomeAddress/City");
            Assert.IsType<OperationImportSegment>(path.FirstSegment);
            path.LastSegment.ShouldBePropertySegment(HardCodedTestModel.GetAddressCityProperty());
        }

        [Fact]
        public void ComplexServiceOperationThrowsRightErrorWhenFollowedByUnrecognizedSegment()
        {
            Action parsePath = () => PathFunctionalTestsUtil.RunParsePath("GetSomeAddress/foo");
            parsePath.Throws<ODataUnrecognizedPathException>(Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "foo"));
        }

        [Fact]
        public void EntityServiceOperationIsComposable()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetCoolestPerson/Fully.Qualified.Namespace.Employee");
            Assert.IsType<OperationImportSegment>(path.FirstSegment);
            path.LastSegment.ShouldBeTypeSegment(HardCodedTestModel.GetEmployeeType());
        }

        [Fact]
        public void EntityServiceOperationThrowsRightErrorWhenFollowedByUnrecognizedSegment()
        {
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("GetCoolestPerson/foo", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "foo"));
        }

        [Fact]
        public void EntitySetServiceOperationIsComposable()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetCoolPeople(1)");
            Assert.IsType<OperationImportSegment>(path.FirstSegment);
            var ns = path.LastSegment.ShouldBeSimpleKeySegment(1).NavigationSource;
            Assert.Same(ns, HardCodedTestModel.GetPeopleSet());
        }

        [Fact]
        public void EntitySetServiceOperationThrowsRightErrorWhenFollowedByUnrecognizedSegment()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("GetCoolPeople/foo", SRResources.RequestUriProcessor_SyntaxError);
        }

        [Fact]
        public void PrimitiveCollectionOperationThrowsRightErrorWhenFollowedByUnrecognizedSegment()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("GetSomeNumbers/foo", Error.Format(SRResources.RequestUriProcessor_CannotQueryCollections, "GetSomeNumbers"));
        }

        [Fact]
        public void ComplexCollectionServiceOperationThrowsRightErrorWhenFollowedByUnrecognizedSegment()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("GetSomeAddresses/foo", Error.Format(SRResources.RequestUriProcessor_CannotQueryCollections, "GetSomeAddresses"));
        }

        [Fact]
        public void SimpleKeyLookup()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs(1)");
            Assert.Same(HardCodedTestModel.GetDogsSet(), path.LastSegment.ShouldBeSimpleKeySegment(1).NavigationSource);
        }

        [Fact]
        public void SimpleKeyLookupWithKeysAsSegments()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/Dogs/1")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash }.ParsePath();
            path.LastSegment.ShouldBeSimpleKeySegment(1);
        }

        [Fact]
        public void SimpleKeyLookupWithKeysAsSegmentsFollowedByNavigation()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/People/1/Birthdate")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash }.ParsePath();
            path.LastSegment.ShouldBePropertySegment(HardCodedTestModel.GetPersonBirthdateProp());
        }

        [Fact]
        public void UseEscapeMarkerWithTypeSegmentInKeyAsSegment()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/People/$/Fully.Qualified.Namespace.Employee")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash }.ParsePath();
            path.LastSegment.ShouldBeTypeSegment(new EdmCollectionType(new EdmEntityTypeReference(HardCodedTestModel.GetEmployeeType(), false)));
        }

        [Fact]
        public void SimpleTemplatedKeyLookupWithKeysAsSegments()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/Dogs/{k1}")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash, EnableUriTemplateParsing = true }.ParsePath();
            var keySegment = Assert.IsType<KeySegment>(path.LastSegment);
            KeyValuePair<string, object> keypair = keySegment.Keys.Single();
            Assert.Equal("ID", keypair.Key);

            var uriExpression = Assert.IsType<UriTemplateExpression>(keypair.Value);
            Assert.Equal("{k1}", uriExpression.LiteralText);
            var keyType = (keySegment.EdmType as IEdmEntityType).DeclaredKey.Single().Type;
            Assert.Same(keyType, uriExpression.ExpectedType);
        }

        [Fact]
        public void UseTemplatedKeyWithPathTemplateSegmentInKeyAsSegmentShouldWork()
        {
            var paths = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/Dogs/{k1}/{k2}")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash, EnableUriTemplateParsing = true }.ParsePath().ToList();
            var keySegment = Assert.IsType<KeySegment>(paths[1]);
            KeyValuePair<string, object> keypair = keySegment.Keys.Single();
            Assert.Equal("ID", keypair.Key);

            var uriExpression = Assert.IsType<UriTemplateExpression>(keypair.Value);
            Assert.Equal("{k1}", uriExpression.LiteralText);
            var keyType = (keySegment.EdmType as IEdmEntityType).DeclaredKey.Single().Type;
            Assert.Same(keyType, uriExpression.ExpectedType);

            var pathTemplateSegment = Assert.IsType<PathTemplateSegment>(paths[2]);
            Assert.Equal("{k2}", pathTemplateSegment.LiteralText);
        }

        [Fact]
        public void UseEscapeMarkerWithTemplatedKeyTypeSegmentInKeyAsSegmentShouldBeParsedAsPathTemplateSegment()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/Dogs/$/{k1}")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash, EnableUriTemplateParsing = true }.ParsePath();
            var pathTemplateSegment = Assert.IsType<PathTemplateSegment>(path.LastSegment);
            Assert.Equal("{k1}", pathTemplateSegment.LiteralText);
        }

        [Fact]
        public void RelativeFullUriShouldBeParsed()
        {
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/service.svc"), new Uri("Dogs", UriKind.Relative));
            var path = parser.ParsePath();
            Assert.Equal(new Uri("http://gobbldygook/service.svc/"), parser.ServiceRoot);
            path.LastSegment.ShouldBeEntitySetSegment(HardCodedTestModel.GetDogsSet());
        }

        [Fact]
        public void TrailingEscapeMarkerShouldBeIgnoredInKeyAsSegment()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/People/$")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash }.ParsePath();
            path.LastSegment.ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet());
        }

        [Fact]
        public void DontUseEscapeSequenceInKeyAsSegment()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/Users/Fully.Qualified.Namespace.User")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash }.ParsePath();
            path.LastSegment.ShouldBeSimpleKeySegment("Fully.Qualified.Namespace.User");
        }

        [Theory]
        [InlineData("Users/@id")]
        [InlineData("Users/%40id")]
        [InlineData("Users/@id?@id='other'")]
        public void KeyAsSegmentTreatsLeadingAtSignAsLiteral(string relativeUri)
        {
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri(relativeUri, UriKind.Relative))
            {
                UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash
            };

            parser.ParsePath().LastSegment.ShouldBeSimpleKeySegment("@id");
        }

        [Theory]
        [InlineData("@", "@")]
        [InlineData("@@id", "@@id")]
        [InlineData("%40id%20with%20spaces", "@id with spaces")]
        [InlineData("%40id%27quote", "@id'quote")]
        [InlineData("%40id%2Fchild", "@id/child")]
        [InlineData("%2540id", "%40id")]
        public void KeyAsSegmentPreservesEscapedAndNonAliasStringValues(string segment, string expected)
        {
            var root = new Uri("http://host/service/");
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, root, new Uri(root, "Users/" + segment)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };

            parser.ParsePath().LastSegment.ShouldBeSimpleKeySegment(expected);
            parser.ParsePath().LastSegment.ShouldBeSimpleKeySegment(expected);
        }

        [Theory]
        [InlineData("People/@id")]
        [InlineData("People/@id?@id=1")]
        public void KeyAsSegmentRejectsAliasTextForNumericKeys(string relativeUri)
        {
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri(relativeUri, UriKind.Relative)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };

            Assert.Throws<ODataException>(() => parser.ParsePath());

            var validParser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("People/1", UriKind.Relative)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };
            validParser.ParsePath().LastSegment.ShouldBeSimpleKeySegment(1);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(4096)]
        public void KeyAsSegmentPreservesLongAtSignStringKeys(int length)
        {
            string key = "@" + new string('a', length);
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("Users/" + key, UriKind.Relative)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };

            parser.ParsePath().LastSegment.ShouldBeSimpleKeySegment(key);
        }

        [Fact]
        public void KeyAsSegmentDoesNotCreateAnEmptyKeyForTrailingSlash()
        {
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("Users/", UriKind.Relative)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };

            var segment = Assert.IsType<EntitySetSegment>(Assert.Single(parser.ParsePath()));

            Assert.Equal("Users", segment.EntitySet.Name);
        }

        [Fact]
        public void KeyAsSegmentKeepsNavigationKeysSeparateFromQueryAliases()
        {
            var model = new EdmModel();
            var user = new EdmEntityType("Tests", "User");
            user.AddKeys(user.AddStructuralProperty("ID", EdmPrimitiveTypeKind.String, false));
            var derived = new EdmEntityType("Tests", "VipUser", user);
            var children = user.AddUnidirectionalNavigation(new EdmNavigationPropertyInfo { Name = "Children", Target = user, TargetMultiplicity = EdmMultiplicity.Many });
            var container = new EdmEntityContainer("Tests", "Container");
            var users = container.AddEntitySet("Users", user);
            users.AddNavigationTarget(children, users);
            model.AddElement(user);
            model.AddElement(derived);
            model.AddElement(container);
            var root = new Uri("http://host/service/");
            var request = new Uri(root, "Users/@id/Tests.VipUser/Children/@child?$filter=ID eq @id&@id='other'&$select=ID");
            var parser = new ODataUriParser(model, root, request) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };

            ODataUri parsed = parser.ParseUri();

            Assert.Equal(new[] { "@id", "@child" }, parsed.Path.OfType<KeySegment>().Select(segment => Assert.IsType<string>(Assert.Single(segment.Keys).Value)));
            Assert.Same(derived, Assert.Single(parsed.Path.OfType<TypeSegment>()).EdmType);
            var filter = Assert.IsType<BinaryOperatorNode>(parsed.Filter.Expression);
            Assert.Equal("@id", Assert.IsType<ParameterAliasNode>(filter.Right).Alias);
            Assert.Equal("other", Assert.IsType<ConstantNode>(parser.ParameterAliasNodes["@id"]).Value);
            Assert.Equal("ID", Assert.IsType<PathSelectItem>(Assert.Single(parsed.SelectAndExpand.SelectedItems)).SelectedPath.LastSegment.Identifier);
            var reparsed = new ODataUriParser(model, root, parsed.BuildUri(ODataUrlKeyDelimiter.Slash)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };
            Assert.Equal(new[] { "@id", "@child" }, reparsed.ParsePath().OfType<KeySegment>().Select(segment => Assert.IsType<string>(Assert.Single(segment.Keys).Value)));
        }

        [Theory]
        [InlineData("Users(@id)", false)]
        [InlineData("Users(ID=@id)", false)]
        [InlineData("Users(@id)", true)]
        [InlineData("Users(ID=@id)", true)]
        public void ParenthesizedKeyAliasIsPreservedWhenParsingTheFullUri(string path, bool select)
        {
            var model = new EdmModel();
            var user = new EdmEntityType("Tests", "User");
            var property = user.AddStructuralProperty("ID", EdmPrimitiveTypeKind.String, false);
            user.AddKeys(property);
            var container = new EdmEntityContainer("Tests", "Container");
            container.AddEntitySet("Users", user);
            model.AddElement(user);
            model.AddElement(container);
            var root = new Uri("http://host/service/");
            string options = select ? "&$select=ID" : "";
            var parser = new ODataUriParser(model, root, new Uri(root, path + "?@id='other'" + options)) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash };

            var parsed = parser.ParseUri();

            var key = Assert.Single(Assert.IsType<KeySegment>(parsed.Path.LastSegment).Keys);
            Assert.Equal("ID", key.Key);
            var alias = Assert.IsType<FunctionParameterAliasToken>(key.Value);
            Assert.Equal("@id", alias.Alias);
            Assert.Same(property.Type, alias.ExpectedParameterType);
            if (select)
            {
                Assert.Equal("ID", Assert.IsType<PathSelectItem>(Assert.Single(parsed.SelectAndExpand.SelectedItems)).SelectedPath.LastSegment.Identifier);
            }
        }

        [Fact]
        public void UseMultipleEscapeSequencesWithCountInKeyAsSegment()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/$/$/People/1/$/$/MyDog/$/$/MyPeople/$/$/$count/$/$")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash }.ParsePath();
            path.LastSegment.ShouldBeCountSegment();
            Assert.Null(path.NavigationSource());
        }

        [Fact]
        public void PathThatIsOnlyEscapeSegments()
        {
            var path = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/$/$/$")) { UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash }.ParsePath();
            Assert.Empty(path);
        }

        [Fact]
        public void AutoComputeForeignKeyReversalInKeyAsSegment()
        {
            var path = new ODataUriParser(
                HardCodedTestModel.TestModel,
                new Uri("http://gobbldygook/"),
                new Uri("http://gobbldygook/Dogs/1/LionsISaw/2"))
            {
                UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash
            }.ParsePath();
            path.LastSegment.ShouldBeKeySegment(
                new KeyValuePair<string, object>("ID1", 1),
                new KeyValuePair<string, object>("ID2", 2));
        }

        [Fact]
        public void AutoComputeForeignKeyInKeyAsSegment()
        {
            var path = new ODataUriParser(
                HardCodedTestModel.TestModel,
                new Uri("http://gobbldygook/"),
                new Uri("http://gobbldygook/Dogs/1/LionsISaw/2/Friends/3"))
            {
                UrlKeyDelimiter = ODataUrlKeyDelimiter.Slash
            }.ParsePath();
            path.LastSegment.ShouldBeKeySegment(
                new KeyValuePair<string, object>("ID1", 2),
                new KeyValuePair<string, object>("ID2", 3));
        }

        [Fact]
        public void BoundActionOnEntity()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs(1)/Fully.Qualified.Namespace.Walk");
            Assert.Null(path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetDogWalkAction()).EntitySet);
        }

        [Fact]
        public void BoundActionThatReturnsEntitiesShouldHaveSetComputedCorrectly()
        {
            // Paint action returns a collection of Paintings that the Person created
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.Paint");
            Assert.Same(path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetPersonPaintAction()).
                EntitySet, HardCodedTestModel.GetPaintingsSet());
            Assert.Same(path.NavigationSource(), HardCodedTestModel.GetPaintingsSet());
        }

        [Fact]
        public void BoundActionFromNonDefaultContainerOnEntity()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.Move");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetPersonMoveAction());
        }

        [Fact]
        public void ActionOnEntityCollection()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People/Fully.Qualified.Namespace.FireAll");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFireAllAction());
        }

        [Fact]
        public void FunctionWithoutEntitySetPath()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.AllMyFriendsDogs_NoSet()");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetAllMyFriendsDogs_NoSet());
        }

        [Fact]
        public void CannotAddParametersToActions()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("Context.MoveEveryone(streetAddress='stuff')", Error.Format(SRResources.RequestUriProcessor_SegmentDoesNotSupportKeyPredicates, "Context.MoveEveryone"));
        }

        [Fact]
        public void NothingCanComeAfterAnAction()
        {
            // TODO: We can improve error message drastically when we refactor path parsing
            // The 'Walk' action returns an Address
            PathFunctionalTestsUtil.RunParseErrorPath("Dogs(1)/Fully.Qualified.Namespace.Walk/City", Error.Format(SRResources.RequestUriProcessor_MustBeLeafSegment, "Fully.Qualified.Namespace.Walk"));
        }

        #region Functions

        [Fact]
        public void BoundFunctionOnEntity()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.HasJob");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForHasJob());
        }

        [Fact]
        public void OnlyExactlyMatchingFunctionWithMultipleOverloadsIsReturned()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.HasDog");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetHasDogOverloadWithOneParameter());
        }

        [Fact]
        public void FunctionWithNamedParameter()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.Employee/Fully.Qualified.Namespace.HasDog(inOffice=true)");
            var opSegment = path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForEmployeeHasDogWithTwoParameters());
            opSegment.ShouldHaveParameterCount(1);
            var constantNode = Assert.IsType<ConstantNode>(opSegment.Parameters.SingleOrDefault(p => p.Name == "inOffice").Value);
            Assert.Equal(true, constantNode.Value);
        }

        [Fact]
        public void FunctionWithMultipleNamedParameters()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.HasDog(inOffice=true, name='Fido')");
            var opSegment = path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetHasDogOverloadForPeopleWithThreeParameters());
            opSegment.ShouldHaveParameterCount(2);
            //.And.ShouldHaveConstantParameter("inOffice", true)
            opSegment.ShouldHaveConstantParameter("name", "Fido");
            var constantNode = Assert.IsType<ConstantNode>(opSegment.Parameters.SingleOrDefault(p => p.Name == "inOffice").Value);
            Assert.Equal(true, constantNode.Value);
        }

        [Fact]
        public void FunctionWithAliasedParameters()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.HasDog(inOffice=@x, name=@y)");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetHasDogOverloadForPeopleWithThreeParameters())
                .ShouldHaveParameterCount(2)
                .ShouldHaveSegmentOfParameterAliasNode("inOffice", "@x")
                .ShouldHaveSegmentOfParameterAliasNode("name", "@y");
        }

        [Fact]
        public void FunctionWithPositionalParmeterShouldThrow()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/Fully.Qualified.Namespace.Employee/Fully.Qualified.Namespace.HasDog(true)", Error.Format(SRResources.RequestUriProcessor_SegmentDoesNotSupportKeyPredicates, "Fully.Qualified.Namespace.HasDog"));
        }

        [Fact]
        public void FunctionWithMultiplePositionalParametersShouldThrow()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/Fully.Qualified.Namespace.HasDog(true, 'Fido')", Error.Format(SRResources.RequestUriProcessor_SegmentDoesNotSupportKeyPredicates, "Fully.Qualified.Namespace.HasDog"));
        }

        [Fact]
        public void FunctionsOnCollectionTypesWork()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People/Fully.Qualified.Namespace.AllHaveDog");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForAllHaveDogWithOneParameter());
        }

        [Fact]
        public void FunctionsAreComposable()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.GetMyDog/Color");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
                {
                    s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet()),
                    s => s.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 1)),
                    s => s.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForGetMyDog()),
                    s => s.ShouldBePropertySegment(HardCodedTestModel.GetDogColorProp())
                });
        }

        [Fact]
        public void FunctionWithBogusBracketsThrows()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/Fully.Qualified.Namespace.CanMoveToAddress(address={}})", Error.Format(SRResources.ExpressionLexer_SyntaxError, "11", "address={}}"));
        }

        [Fact]
        public void FunctionBoundToPrimitiveCannotBeInvoked()
        {
            Action parse = () => PathFunctionalTestsUtil.RunParsePath("Vegetables(0)/ID/IsPrime()", ModelBuildingHelpers.GetModelFunctionsOnNonEntityTypes());
            parse.Throws<ODataUnrecognizedPathException>(Error.Format(SRResources.RequestUriProcessor_ValueSegmentAfterScalarPropertySegment, "ID", "IsPrime()"));
        }

        [Fact]
        public void FunctionBoundToComplexWorks()
        {
            var model = ModelBuildingHelpers.GetModelFunctionsOnNonEntityTypes();
            var path = PathFunctionalTestsUtil.RunParsePath("Vegetables(0)/Color/Test.IsDark()", model);

            Assert.Equal(4, path.Count);
            var operationSegment = path.LastSegment.ShouldBeOperationSegment(model.FindOperations("Test.IsDark").Single());
            Assert.Single(operationSegment.Operations);
        }

        [Fact]
        public void FunctionBoundToComplexAreComposable()
        {
            var model = ModelBuildingHelpers.GetModelFunctionsOnNonEntityTypes();
            var path = PathFunctionalTestsUtil.RunParsePath("Vegetables(0)/Color/Test.GetMostPopularVegetableWithThisColor/ID", model);

            var entityType = model.FindType("Test.Vegetable") as IEdmEntityType;
            Assert.NotNull(entityType);
            Assert.Equal(5, path.Count);
            var propertySegment = path.LastSegment.ShouldBePropertySegment(entityType.Properties().Single(p => p.Name == "ID"));
        }

        [Fact]
        public void FunctionBoundToComplexWithParametersWorks()
        {
            var model = ModelBuildingHelpers.GetModelFunctionsOnNonEntityTypes();
            var path = PathFunctionalTestsUtil.RunParsePath("Vegetables(0)/Color/Test.IsDarkerThan(other={\"Blue\":128})", model);

            Assert.Equal(4, path.Count);
            var isDarkerThanFunction = model.FindOperations("Test.IsDarkerThan").ToList().FirstOrDefault();
            var operationSegment = path.LastSegment.ShouldBeOperationSegment(isDarkerThanFunction);
            Assert.Single(operationSegment.Operations);
        }

        [Theory]
        [InlineData("{'Street' : 'stuff1', 'City' : 'stuff'}")]
        [InlineData("{\"Street\" : \"stuff1\", \"City\" : \"stuff\"}")]
        public void FunctionWithComplexParameterInLineThatUsesQuotesWorks(string parameterValue)
        {
            var result = PathFunctionalTestsUtil.RunParsePath($"People(1)/Fully.Qualified.Namespace.CanMoveToAddress(address={parameterValue})");
            var parameters = result.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForCanMoveToAddress()).Parameters;
            var parameter = Assert.Single(parameters);
            var resourceConstant = Assert.IsType<ResourceConstantNode>(parameter.Value);
            Assert.Equal("Fully.Qualified.Namespace.Address", resourceConstant.TypeReference.FullName());
            Assert.Equal(parameterValue.AsMemory(), resourceConstant.LiteralText);

            Assert.Equal(2, resourceConstant.Properties.Count);
            resourceConstant.Properties.First(c => c.Key == "Street").Value.ShouldBeConstantQueryNode("stuff1");
            resourceConstant.Properties.First(c => c.Key == "City").Value.ShouldBeConstantQueryNode("stuff");
        }

        [Fact]
        public void FunctionWithComplexParameterInJsonWithTypeNameWorks()
        {
            string parameterValue = "{\"@odata.type\":\"Fully.Qualified.Namespace.Address\",\"Street\":\"NE 24th St.\",\"City\":\"Redmond\"}";
            var result = PathFunctionalTestsUtil.RunParsePath($"People(1)/Fully.Qualified.Namespace.CanMoveToAddress(address={parameterValue})");
            var parameters = result.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForCanMoveToAddress()).Parameters;
            var parameter = Assert.Single(parameters);

            var resourceConstantNode = Assert.IsType<ResourceConstantNode>(parameter.Value);
            Assert.Equal(parameterValue.AsMemory(), resourceConstantNode.LiteralText);

            Assert.Equal("Fully.Qualified.Namespace.Address", resourceConstantNode.TypeReference.FullName());
            Assert.Equal(2, resourceConstantNode.Properties.Count);
            // resourceConstantNode.Properties.First(c => c.Key == "@odata.type").Value.ShouldBeConstantQueryNode("#Fully.Qualified.Namespace.Address");
            resourceConstantNode.Properties.First(c => c.Key == "Street").Value.ShouldBeConstantQueryNode("NE 24th St.");
            resourceConstantNode.Properties.First(c => c.Key == "City").Value.ShouldBeConstantQueryNode("Redmond");
        }

        [Fact]
        public void FunctionWithComplexParameterInJsonWithNoTypeNameWorks()
        {
            string parameterValue = "{\"Street\":\"NE 24th St.\",\"City\":\"Redmond\"}";
            var result = PathFunctionalTestsUtil.RunParsePath($"People(1)/Fully.Qualified.Namespace.CanMoveToAddress(address={parameterValue})");

            var parameters = result.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForCanMoveToAddress()).Parameters;
            var parameter = Assert.Single(parameters);

            var resourceConstantNode = Assert.IsType<ResourceConstantNode>(parameter.Value);
            Assert.Equal(parameterValue.AsMemory(), resourceConstantNode.LiteralText);

            Assert.Equal("Fully.Qualified.Namespace.Address", resourceConstantNode.TypeReference.FullName());

            resourceConstantNode.Properties.First(c => c.Key == "Street").Value.ShouldBeConstantQueryNode("NE 24th St.");
            resourceConstantNode.Properties.First(c => c.Key == "City").Value.ShouldBeConstantQueryNode("Redmond");
        }
        
        [Fact]
        public void FunctionWithCollectionParameterInJsonWorks()
        {
            string parameterValue = "[\"Barky\",\"Junior\"]";
            var result = PathFunctionalTestsUtil.RunParsePath($"People(1)/Fully.Qualified.Namespace.OwnsTheseDogs(dogNames={parameterValue})");
            var parameters = result.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForOwnsTheseDogs()).Parameters;
            var parameter = Assert.Single(parameters);
            var collectionConstant = Assert.IsType<CollectionConstantNode>(parameter.Value);
            Assert.Equal(parameterValue.AsMemory(), collectionConstant.LiteralText);

            Assert.Equal(2, collectionConstant.Items.Count);
            QueryNode firstItem = collectionConstant.Items.ElementAt(0);
            ConstantNode firstItemNode = firstItem.ShouldBeConstantQueryNode("Barky");
            Assert.Equal("\"Barky\"", firstItemNode.LiteralText);

            QueryNode secondItem = collectionConstant.Items.ElementAt(1);
            ConstantNode secondItemNode = secondItem.ShouldBeConstantQueryNode("Junior");
            Assert.Equal("\"Junior\"", secondItemNode.LiteralText);
        }

        [Fact]
        public void FunctionWithEmptyCollectionParameterInJsonWorks()
        {
            // Focused coverage for issue #3510: an empty collection literal still binds through the
            // non-SingleValueNode branch of FunctionCallBinder.BindSegmentParameters and yields an
            // empty CollectionConstantNode parameter value.
            string parameterValue = "[]";
            var result = PathFunctionalTestsUtil.RunParsePath($"People(1)/Fully.Qualified.Namespace.OwnsTheseDogs(dogNames={parameterValue})");
            var parameters = result.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForOwnsTheseDogs()).Parameters;
            var parameter = Assert.Single(parameters);
            var collectionConstant = Assert.IsType<CollectionConstantNode>(parameter.Value);
            Assert.Equal(parameterValue.AsMemory(), collectionConstant.LiteralText);
            Assert.Empty(collectionConstant.Items);
        }

        [Fact]
        public void FunctionWithCollectionOfComplexParameterInJsonWorks()
        {
            string resource1 = "{\"Street\":\"NE 24th St.\",\"City\":\"Redmond\"}";
            string resource2 = "{\"Street\":\"Pine St.\",\"City\":\"Seattle\"}";
            string parameterValue = $"[{resource1},{resource2}]";

            var result = PathFunctionalTestsUtil.RunParsePath($"People(1)/Fully.Qualified.Namespace.CanMoveToAddresses(addresses={parameterValue})");

            var parameters = result.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForCanMoveToAddresses()).Parameters;
            var parameter = Assert.Single(parameters);
            var segmentParameter = Assert.IsType<OperationSegmentParameter>(parameter);
            CollectionConstantNode parameterNode = Assert.IsType<CollectionConstantNode>(segmentParameter.Value);
            Assert.Equal(parameterValue.AsMemory(), parameterNode.LiteralText);

            Assert.Equal(2, parameterNode.Items.Count);

            ResourceConstantNode firstItem = Assert.IsType<ResourceConstantNode>(parameterNode.Items.ElementAt(0));
            Assert.Equal(resource1.AsMemory(), firstItem.LiteralText);
            firstItem.Properties.First(c => c.Key == "Street").Value.ShouldBeConstantQueryNode("NE 24th St.");
            firstItem.Properties.First(c => c.Key == "City").Value.ShouldBeConstantQueryNode("Redmond");

            ResourceConstantNode secondItem = Assert.IsType<ResourceConstantNode>(parameterNode.Items.ElementAt(1));
            Assert.Equal(resource2.AsMemory(), secondItem.LiteralText);
            secondItem.Properties.First(c => c.Key == "Street").Value.ShouldBeConstantQueryNode("Pine St.");
            secondItem.Properties.First(c => c.Key == "City").Value.ShouldBeConstantQueryNode("Seattle");
        }

        [Fact]
        public void AmbiguousFunctionCallThrows()
        {
            Action parse = () => PathFunctionalTestsUtil.RunParsePath("Vegetables(0)/Test.Foo(p2='1')", ModelBuildingHelpers.GetModelWithFunctionOverloadsWithSameParameterNames());
            parse.Throws<ODataException>(Error.Format(SRResources.FunctionOverloadResolver_NoSingleMatchFound, "Test.Foo", "p2"));
        }

        [Fact]
        public void ActionBoundToComplexTypeWorks()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/MyAddress/Fully.Qualified.Namespace.ChangeState");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetChangeStateAction());
        }

        [Fact]
        public void ActionBoundToPrimitiveThrows()
        {
            Action parse = () => PathFunctionalTestsUtil.RunParsePath("Vegetables(0)/ID/Subtract", ModelBuildingHelpers.GetModelFunctionsOnNonEntityTypes());
            parse.Throws<ODataUnrecognizedPathException>(Error.Format(SRResources.RequestUriProcessor_ValueSegmentAfterScalarPropertySegment, "ID", "Subtract"));
        }

        [Fact]
        public void FunctionWithExpressionParameterThrows()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/Fully.Qualified.Namespace.OwnsTheseDogs(dogNames=Dogs(0))", Error.Format(SRResources.MetadataBinder_UnknownFunction, "Dogs"));
        }

        [Fact]
        public void FunctionWithMultipleParametersWithTheSameNameThrows()
        {
            Action parse = () => PathFunctionalTestsUtil.RunParsePath("Foo(p2='stuff', p2='1')", ModelBuildingHelpers.GetModelWithFunctionWithDuplicateParameterNames());
            parse.Throws<ODataException>(SRResources.FunctionCallParser_DuplicateParameterOrEntityKeyName);
        }

        #endregion

        [Fact]
        public void StructuralPropertyOnEntity()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Birthdate");
            var segment = path.LastSegment.ShouldBePropertySegment(HardCodedTestModel.GetPersonBirthdateProp());
            Assert.Same(HardCodedTestModel.GetPersonBirthdateProp().Type.Definition, segment.EdmType);
        }

        [Fact]
        public void OpenPropertyOnOpenEntity()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Paintings(1)/SomeOpenProp");
            var segment = path.LastSegment.ShouldBeDynamicPathSegment("SomeOpenProp");
            Assert.Null(segment.EdmType);
        }

        [Fact]
        public void OpenPropertyOnOpenComplex()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/MyOpenAddress/SomeOpenProp");
            var segment = path.LastSegment.ShouldBeDynamicPathSegment("SomeOpenProp");
            Assert.Null(segment.EdmType);
        }

        [Fact]
        public void NavigationPropertyOnEntity()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/MyDog");
            var segment = path.LastSegment.ShouldBeNavigationPropertySegment(HardCodedTestModel.GetPersonMyDogNavProp());
            Assert.Same(HardCodedTestModel.GetDogsSet(), segment.NavigationSource);
            Assert.Same(HardCodedTestModel.GetDogsSet(), path.NavigationSource());
        }

        [Fact]
        public void CollectionNavigationPropertyWithMissingEntitySetShouldNotThrow()
        {
            var model = ModelBuildingHelpers.GetTestModelForNavigationPropertyBinding();
            var path = new ODataUriParser(model, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/Vegetables(1)/GenesModified")).ParsePath();
            Assert.Equal("GenesModified", path.LastSegment.Identifier);
        }

        [Fact]
        public void SingletonNonNullableNavigationPropertyWithMissingEntitySetShouldThrow()
        {
            var model = ModelBuildingHelpers.GetTestModelForNavigationPropertyBinding();
            Action parse = () => new ODataUriParser(model, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/Vegetables(1)/KeyGene")).ParsePath();
            parse.Throws<ODataException>("The target Entity Set of Navigation Property 'KeyGene' could not be found. This is most likely an error in the IEdmModel.");
        }

        [Fact]
        public void SingletonNullableNavigationPropertyWithMissingEntitySetShouldNotThrow()
        {
            var model = ModelBuildingHelpers.GetTestModelForNavigationPropertyBinding();
            var path = new ODataUriParser(model, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/Vegetables(1)/DefectiveGene")).ParsePath();
            Assert.Equal("DefectiveGene", path.LastSegment.Identifier);
        }

        [Fact]
        public void ActionImportWithNoReturnEntitySet()
        {
            var model = ModelBuildingHelpers.GetModelWithActionWithMissingReturnSet();

            // We want a descriptive error message, and do NOT want a ODataUriParserException so the service implementor does not blindly surface this to users
            var path = new ODataUriParser(model, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/ActionWithMissingReturnSet")).ParsePath();
            path.LastSegment.ShouldBeOperationImportSegment(model.FindDeclaredOperationImports("ActionWithMissingReturnSet").Single());
        }

        [Fact]
        public void ServiceOperationWithNoReturnEntitySet()
        {
            var model = ModelBuildingHelpers.GetModelWithServiceOperationWithMissingReturnSet();

            // We want a descriptive error message, and do NOT want a ODataUriParserException so the service implementor does not blindly surface this to users
            var path = new ODataUriParser(model, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/GetVegetableWithMissingSet")).ParsePath();
            path.LastSegment.ShouldBeOperationImportSegment(model.FindDeclaredOperationImports("GetVegetableWithMissingSet").Single());
        }

        [Fact]
        public void CastShouldBeAllowedOnSingleEntity()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(2)/Fully.Qualified.Namespace.Employee");
            var typeSegment = path.LastSegment.ShouldBeTypeSegment(HardCodedTestModel.GetEmployeeType());
            Assert.Same(HardCodedTestModel.GetPeopleSet(), typeSegment.NavigationSource);
            Assert.Same(HardCodedTestModel.GetPeopleSet(), path.NavigationSource());
        }

        [Fact]
        public void CastShouldBeAllowedOnEntityCollection()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People/Fully.Qualified.Namespace.Employee");
            var typeSegment = path.LastSegment.ShouldBeTypeSegment(new EdmCollectionType(new EdmEntityTypeReference(HardCodedTestModel.GetEmployeeType(), false)));
            Assert.Same(HardCodedTestModel.GetPeopleSet(), typeSegment.NavigationSource);
        }

        [Fact]
        public void CastShouldBeAllowedOnSingleComplexValueCollection()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/MyAddress/Fully.Qualified.Namespace.HomeAddress");
            path.LastSegment.ShouldBeTypeSegment(HardCodedTestModel.GetHomeAddressType());
        }

        [Fact]
        public void CastShouldBeAllowedOnComplexValueCollection()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/PreviousAddresses/Fully.Qualified.Namespace.HomeAddress");
            path.LastSegment.ShouldBeTypeSegment(new EdmCollectionType(new EdmComplexTypeReference(HardCodedTestModel.GetHomeAddressType(), false)));
        }

        [Fact]
        public void InvalidCastShouldNotBeAllowedOnSingleComplex()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/MyAddress/Fully.Qualified.Namespace.OpenAddress", Error.Format(SRResources.RequestUriProcessor_InvalidTypeIdentifier_UnrelatedType, "Fully.Qualified.Namespace.OpenAddress", HardCodedTestModel.GetAddressType().FullName()));
        }

        [Fact]
        public void InvalidCastShouldNotBeAllowedOnComplexCollection()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/PreviousAddresses/Fully.Qualified.Namespace.OpenAddress", Error.Format(SRResources.RequestUriProcessor_InvalidTypeIdentifier_UnrelatedType, "Fully.Qualified.Namespace.OpenAddress", HardCodedTestModel.GetAddressType().FullName()));
        }

        [Fact]
        public void InvalidCastShouldNotBeAllowedOnSingleEntity()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("Dogs(2)/Fully.Qualified.Namespace.Person", Error.Format(SRResources.RequestUriProcessor_InvalidTypeIdentifier_UnrelatedType, "Fully.Qualified.Namespace.Person", HardCodedTestModel.GetDogType().FullName()));
        }

        [Fact]
        public void InvalidCastShouldNotBeAllowedOnEntityCollection()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("Dogs/Fully.Qualified.Namespace.Person", Error.Format(SRResources.RequestUriProcessor_InvalidTypeIdentifier_UnrelatedType, "Fully.Qualified.Namespace.Person", HardCodedTestModel.GetDogType().FullName()));
        }

        [Fact]
        public void KeyLookupsCanBeOnCollectionNavigationProperties()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs(1)/MyPeople(2)");
            var keySegment = path.LastSegment.ShouldBeSimpleKeySegment(2);
            Assert.Same(HardCodedTestModel.GetPeopleSet(), keySegment.NavigationSource);
            Assert.Same(HardCodedTestModel.GetPeopleSet(), path.NavigationSource());
        }

        [Fact]
        public void MultipartKeyLookup()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Lions(ID1=32, ID2=64)");
            path.FirstSegment.ShouldBeEntitySetSegment(HardCodedTestModel.GetLionSet());
            path.LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID1", 32), new KeyValuePair<string, object>("ID2", 64));
        }

        [Fact]
        public void KeysExpressionsCanHaveWhitespace()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs( ID  =  1 )");
            path.LastSegment.ShouldBeSimpleKeySegment(1);
        }

        [Fact]
        public void KeysDuplicatedError()
        {
            Action action = () => PathFunctionalTestsUtil.RunParsePath("Dogs( ID  =  1, ID  =  1)");
            action.Throws<ODataException>(SRResources.FunctionCallParser_DuplicateParameterOrEntityKeyName);
        }

        [Fact]
        public void TypeCastOnCollectionHasCollectionType()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People/Fully.Qualified.Namespace.Employee");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet()),
                s => s.ShouldBeTypeSegment(new EdmCollectionType(new EdmEntityTypeReference(HardCodedTestModel.GetEmployeeType(), false))),
            });
        }

        [Fact]
        public void KeysExpressionsCanAppearOnTypeSegments()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People/Fully.Qualified.Namespace.Employee(1)");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet()),
                s => s.ShouldBeTypeSegment(new EdmCollectionType(new EdmEntityTypeReference(HardCodedTestModel.GetEmployeeType(), false))),
                s => s.ShouldBeSimpleKeySegment(1)
            });
        }

        [Fact]
        public void DerivedPropertyAccessAfterKeysExpressionsOnTypeSegmentIsOk()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People/Fully.Qualified.Namespace.Manager(1)/NumberOfReports");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet()),
                s => s.ShouldBeTypeSegment(new EdmCollectionType(new EdmEntityTypeReference(HardCodedTestModel.GetManagerType(), false))),
                s => s.ShouldBeSimpleKeySegment(1),
                s => s.ShouldBePropertySegment(HardCodedTestModel.GetManagerNumberOfReportsProp())
            });
        }

        [Fact]
        public void MultipartKeysExpressionsCanHaveWhitespace()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Lions( ID1 = 32  ,   ID2   =    64    )");
            path.FirstSegment.ShouldBeEntitySetSegment(HardCodedTestModel.GetLionSet());
            path.LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID1", 32), new KeyValuePair<string, object>("ID2", 64));
        }

        [Fact]
        public void NumberOfKeyExpressionsCanBeLessThanNumberOfDeclaredKeysIfPreviousSegmentHasReferentialIntegrityConstraint()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(32)/MyLions(64)");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet()),
                s => s.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 32)),
                s => s.ShouldBeNavigationPropertySegment(HardCodedTestModel.GetPersonMyLionsNavProp()),
                s => s.ShouldBeKeySegment(new KeyValuePair<string, object>("ID1", 32), new KeyValuePair<string, object>("ID2", 64))
            });
        }

        [Fact]
        public void ExplicitKeysCanBeNamed()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(32)/MyLions(ID2=64)");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet()),
                s => s.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 32)),
                s => s.ShouldBeNavigationPropertySegment(HardCodedTestModel.GetPersonMyLionsNavProp()),
                s => s.ShouldBeKeySegment(new KeyValuePair<string, object>("ID1", 32), new KeyValuePair<string, object>("ID2", 64))
            });
        }

        [Fact]
        public void IfKeyIsExplicitlySetToValueOfImplicitKeyThrowError()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(32)/MyLions(ID1=64)", Error.Format(SRResources.BadRequest_KeyMismatch, HardCodedTestModel.GetLionType().FullName()));
        }

        [Fact]
        public void KeyLookupCannotAppearAfterBatchReference()
        {
            ODataUriParser parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/$42(notgood)"));
            parser.BatchReferenceCallback = contentId => new BatchReferenceSegment(contentId, HardCodedTestModel.GetDogType(), HardCodedTestModel.GetDogsSet());
            var batchReferenceCallbackClone = parser.BatchReferenceCallback;
            Assert.Equal(parser.BatchReferenceCallback, batchReferenceCallbackClone);

            Action parse = () => parser.ParsePath();

            parse.Throws<ODataException>(SRResources.RequestUriProcessor_SyntaxError);
        }

        [Fact]
        public void EntityReferenceCannotAppearAfterBatchReference()
        {
            ODataUriParser parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/$42/$ref"));
            parser.BatchReferenceCallback = contentId =>
            {
                Assert.Equal("$42", contentId);
                return new BatchReferenceSegment(contentId, HardCodedTestModel.GetDogType(), HardCodedTestModel.GetDogsSet());
            };

            var path = parser.ParsePath();
            path.LastSegment.ShouldBeReferenceSegment(HardCodedTestModel.GetDogsSet());
        }

        [Fact]
        public void EntitySetKeyWithOpertionalSuffix()
        {
            // long
            PathFunctionalTestsUtil.RunParsePath("Pet1Set(102)/").LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 102L));
            PathFunctionalTestsUtil.RunParsePath("Pet1Set(102l)/").LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 102L));

            // single
            PathFunctionalTestsUtil.RunParsePath("Pet2Set(102.0)/").LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 102F));
            PathFunctionalTestsUtil.RunParsePath("Pet2Set(102.0F)/").LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 102f));

            // double
            PathFunctionalTestsUtil.RunParsePath("Pet3Set(12.0)/").LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 12d));
            PathFunctionalTestsUtil.RunParsePath("Pet3Set(12d)/").LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 12D));

            // decimal
            PathFunctionalTestsUtil.RunParsePath("Pet4Set(102.0)/").LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 102m));
            PathFunctionalTestsUtil.RunParsePath("Pet4Set(102m)/").LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 102M));
        }

#if !NETCOREAPP
        [Fact]
        public void EntitySetKeyWithUnmatchType()
        {
            // long
            PathFunctionalTestsUtil.RunParseErrorPath("Pet1Set(102F)/", Strings.RequestUriProcessor_SyntaxError);
            PathFunctionalTestsUtil.RunParseErrorPath("Pet1Set(9223372036854775808)/" /*bigger than long*/, Strings.RequestUriProcessor_SyntaxError);

            // single
            PathFunctionalTestsUtil.RunParseErrorPath("Pet2Set(102.0D)/", Strings.RequestUriProcessor_SyntaxError);
            PathFunctionalTestsUtil.RunParseErrorPath("Pet2Set(3402823000000000000000000000000000000000)/" /*bigger than Single*/, Strings.RequestUriProcessor_SyntaxError);

            // double
            PathFunctionalTestsUtil.RunParseErrorPath("Pet3Set(12M)/", Strings.RequestUriProcessor_SyntaxError);

            // decimal
            PathFunctionalTestsUtil.RunParseErrorPath("Pet4Set(102F)/", Strings.RequestUriProcessor_SyntaxError);
            PathFunctionalTestsUtil.RunParseErrorPath("Pet4Set(79228162514264337593543950336)/", Strings.RequestUriProcessor_SyntaxError);
        }
#endif

        [Fact]
        public void FunctionParameterWithOpertianalSuffix()
        {
            // long
            PathFunctionalTestsUtil.RunParsePath("GetPet1(id=102)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet1())
                .ShouldHaveParameterCount(1)
                .ShouldHaveConstantParameter("id", 102L);
            PathFunctionalTestsUtil.RunParsePath("GetPet1(id=102L)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet1())
                .ShouldHaveParameterCount(1)
                .ShouldHaveConstantParameter("id", 102L);

            // float
            PathFunctionalTestsUtil.RunParsePath("GetPet2(id=102)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet2())
                .ShouldHaveParameterCount(1)
                .ShouldHaveConstantParameter("id", 102F);
            PathFunctionalTestsUtil.RunParsePath("GetPet2(id=102F)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet2())
                .ShouldHaveParameterCount(1)
                .ShouldHaveConstantParameter("id", 102F);

            // double
            PathFunctionalTestsUtil.RunParsePath("GetPet3(id=102.0)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet3())
                .ShouldHaveParameterCount(1)
                .ShouldHaveConstantParameter("id", 102D);
            PathFunctionalTestsUtil.RunParsePath("GetPet3(id=102D)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet3())
                .ShouldHaveParameterCount(1)
                .ShouldHaveConstantParameter("id", 102D);

            // decimal
            PathFunctionalTestsUtil.RunParsePath("GetPet4(id=102.0)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet4())
                .ShouldHaveParameterCount(1)
                .ShouldHaveConstantParameter("id", 102M);
            PathFunctionalTestsUtil.RunParsePath("GetPet4(id=102M)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet4())
                .ShouldHaveParameterCount(1)
                .ShouldHaveConstantParameter("id", 102M);
        }

        [Fact]
        public void FunctionParameterDoublePrecision()
        {
            PathFunctionalTestsUtil.RunParsePath("GetPet3(id=1.0099999904632568)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet3()).ShouldHaveParameterCount(1).ShouldHaveConstantParameter("id", 1.0099999904632568D);
        }

#if !NETCOREAPP
        [Fact]
        public void FunctionParameterSinglePrecision()
        {
            PathFunctionalTestsUtil.RunParsePath("GetPet2(id=-3.40282347E+38)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet2()).ShouldHaveParameterCount(1).ShouldHaveConstantParameter("id", -3.40282347E+38F);
        }

        [Fact]
        public void FunctionParameterDecimalBound()
        {
            PathFunctionalTestsUtil.RunParsePath("GetPet4(id=79228162514264337593543950335)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet4()).ShouldHaveParameterCount(1).ShouldHaveConstantParameter("id", 79228162514264337593543950335M);
            PathFunctionalTestsUtil.RunParsePath("GetPet4(id=-79228162514264337593543950335)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet4()).ShouldHaveParameterCount(1).ShouldHaveConstantParameter("id", -79228162514264337593543950335M);
        }
#endif

        [Fact]
        public void FunctionParameterBooleanTrue()
        {
            PathFunctionalTestsUtil.RunParsePath("GetPet5(id=true)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet5()).ShouldHaveParameterCount(1).ShouldHaveConstantParameter("id", true);

            PathFunctionalTestsUtil.RunParsePath("GetPet5(id=false)").LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet5()).ShouldHaveParameterCount(1).ShouldHaveConstantParameter("id", false);

            PathFunctionalTestsUtil.RunParseErrorPath("GetPet5(id=1)", Error.Format(SRResources.LiteralBinder_CannotConvertPrimitiveValue, "1", "Edm.Boolean"));
        }

        [Fact]
        public void FunctionParameterWithUnmatchType()
        {
            // long
            PathFunctionalTestsUtil.RunParseErrorPath("GetPet1(id=102F)", Error.Format(SRResources.LiteralBinder_CannotConvertPrimitiveValue, "102F", "Edm.Int64"));
            PathFunctionalTestsUtil.RunParseErrorPath("GetPet1(id=9223372036854775808)" /*bigger than long*/, Error.Format(SRResources.LiteralBinder_CannotConvertPrimitiveValue, "9223372036854775808", "Edm.Int64"));

            // single
            PathFunctionalTestsUtil.RunParseErrorPath("GetPet2(id=102.0D)", Error.Format(SRResources.LiteralBinder_CannotConvertPrimitiveValue, "102.0D", "Edm.Single"));
            PathFunctionalTestsUtil.RunParseErrorPath("GetPet2(id=3402823000000000000000000000000000000000)" /*bigger than Single*/, Error.Format(SRResources.LiteralBinder_CannotConvertPrimitiveValue, "3402823000000000000000000000000000000000", "Edm.Single"));

            // double
            PathFunctionalTestsUtil.RunParseErrorPath("GetPet3(id=12M)", Error.Format(SRResources.LiteralBinder_CannotConvertPrimitiveValue, "12M", "Edm.Double"));

            // decimal
            // TODO: Whether different type should throw exception even when 102F can be promoted to 102M?
            //PathFunctionalTestsUtil.RunParseErrorPath("GetPet4(id=102F)", Strings.ODataUriUtils_ConvertFromUriLiteralTypeVerificationFailure("Edm.Decimal", "102"));

            Action parse = () => PathFunctionalTestsUtil.RunParsePath("GetPet4(id=79228162514264337593543950336)");
            Assert.Throws<OverflowException>(parse);
        }

        [Fact]
        public void KeyLookupCannotAppearTwiceInARow()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("Dogs(1)(2)", SRResources.RequestUriProcessor_SyntaxError);
        }

        [Fact]
        public void KeyLookupCannotAppearAfterStructuralProperty()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("Dogs(1)/Color(1)", SRResources.RequestUriProcessor_SyntaxError);
        }

        [Fact]
        public void KeyLookupCannotAppearAfterMetadata()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("$metadata(1)", SRResources.RequestUriProcessor_SyntaxError);
        }

        [Fact]
        public void KeyLookupCannotAppearAfterCount()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("Dogs(1)/MyPeople/$count(1)", SRResources.RequestUriProcessor_SyntaxError);
        }

        [Fact]
        public void KeyLookupCannotAppearAfterNamedStream()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("Dogs(1)/NamedStream(1)", SRResources.RequestUriProcessor_SyntaxError);
        }

        [Fact]
        public void KeyLookupCannotAppearAfterVoidServiceOperation()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("GetNothing(1)", Error.Format(SRResources.RequestUriProcessor_SegmentDoesNotSupportKeyPredicates, "GetNothing"));
        }

        [Fact]
        public void KeyLookupCannotAppearAfterNonComposableFunctionWithoutParameters()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/Fully.Qualified.Namespace.AllMyFriendsDogsNonComposable(1)", Error.Format(SRResources.RequestUriProcessor_MustBeLeafSegment, "Fully.Qualified.Namespace.AllMyFriendsDogsNonComposable"));
        }

        [Fact]
        public void KeyLookupCanAppearAfterComposableFunctionWithoutParameters()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetCoolPeople(1)");
            path.FirstSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetCoolPeople());
        }

        [Fact]
        public void KeyLookupCannotAppearAfterFunctionWithParameters()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/Fully.Qualified.Namespace.AllMyFriendsDogs(inOffice=true)(1)", Error.Format(SRResources.ExpressionLexer_SyntaxError, 14, "inOffice=true)(1"));
        }

        [Fact]
        public void BatchRequest()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("$batch");
            path.LastSegment.ShouldBeBatchSegment();
            Assert.Null(path.NavigationSource());
        }

        [Fact]
        public void BatchCannotAppearAfterSomethingElse()
        {
            // TODO: Error message isn't great, could improve
            PathFunctionalTestsUtil.RunParseErrorPath("Dogs/$batch", Error.Format(SRResources.RequestUriProcessor_CannotQueryCollections, "Dogs"));
        }

        [Fact]
        public void CountOnEntitySetIsValid()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs/$count");
            path.LastSegment.ShouldBeCountSegment();
        }

        [Fact]
        public void CountOnCollectionReturnedByFunctionIsValid()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(0)/Fully.Qualified.Namespace.AllMyFriendsDogs/$count");
            path.LastSegment.ShouldBeCountSegment();
        }

        [Fact]
        public void CountCanAppearOnCollectionNavigationProperties()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs(1)/MyPeople/$count");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetDogsSet()),
                s => s.ShouldBeSimpleKeySegment(1),
                s => s.ShouldBeNavigationPropertySegment(HardCodedTestModel.GetDogMyPeopleNavProp()),
                s => s.ShouldBeCountSegment()
            });
        }

        [Fact]
        public void CountCannotAppearOnSingleNavigationProperties()
        {
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("People(1)/MyDog/$count",
                "The request URI is not valid. $count cannot be applied to the segment 'MyDog' since $count can only follow an entity set, a collection navigation property, a structural property of collection type, an operation returning collection type or an operation import returning collection type.");
        }

        [Fact]
        public void ValidMetadataRequest()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("$metadata");
            path.LastSegment.ShouldBeMetadataSegment();
            Assert.Null(path.NavigationSource());
        }

        [Fact]
        public void NothingCanAppearAfterMetadata()
        {
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("$metadata/Dogs", Error.Format(SRResources.RequestUriProcessor_MustBeLeafSegment, "$metadata"));
        }

        [Fact]
        public void MetadataCannotAppearAfterAnotherSegment()
        {
            // TODO: We can improve error message drastically when we refactor path parsing
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("People(1)/$metadata", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "$metadata"));
        }

        [Fact]
        public void KeyLookupOnSingleTypeCastIsInvalid()
        {
            PathFunctionalTestsUtil.RunParseErrorPath("People(1)/Fully.Qualified.Namespace.Employee(1)", SRResources.RequestUriProcessor_SyntaxError);
        }

        [Fact]
        public void ComplexTypesCanBeCasted()
        {
            //PathFunctionalTestsUtil.RunParseErrorPath("People(1)/MyAddress/Fully.Qualified.Namespace.Address", ODataErrorStrings.RequestUriProcessor_ResourceNotFound("Fully.Qualified.Namespace.Address"));
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/MyAddress/Fully.Qualified.Namespace.Address");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet()),
                s => s.ShouldBeSimpleKeySegment(1),
                s => s.ShouldBePropertySegment(HardCodedTestModel.GetPersonAddressProp()),
                s => s.ShouldBeTypeSegment(HardCodedTestModel.GetAddressType())
            });
        }

        [Fact]
        public void ValueRequestOnPrimitivePropertyIsValid()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs(1)/Color/$value");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetDogsSet()),
                s => s.ShouldBeSimpleKeySegment(1),
                s => s.ShouldBePropertySegment(HardCodedTestModel.GetDogColorProp()),
                s => s.ShouldBeValueSegment()
            });
        }

        [Fact]
        public void ValueRequestOnComplexPropertyIsValid()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/MyAddress/$value");
            path.LastSegment.ShouldBeValueSegment();
            Assert.Null(path.NavigationSource());
        }

        [Fact]
        public void ValueRequestOnServiceRootIsInvalid()
        {
            // TODO: improve error message wehn refactoring / cleaning up code
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("$value", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "$value"));
        }

        [Fact]
        public void NothingCanAppearAfterValue()
        {
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("People(1)/MyAddress/$value/City", Error.Format(SRResources.RequestUriProcessor_MustBeLeafSegment, "$value"));
        }

        [Fact]
        public void NothingCanAppearAfterEnumValue()
        {
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("Pet2Set(1)/PetColorPattern/$value/City", Error.Format(SRResources.RequestUriProcessor_MustBeLeafSegment, "$value"));
        }

        [Fact]
        public void ReservedWordsAreCaseSensitive()
        {
            // TODO: Should the error message talk about $ being special? Would this be OK if there was a $metaDATA EntitySet? Is that allowed?
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("$metaDATA", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "$metaDATA"));
        }

        [Fact]
        public void DirectValueServiceOperationWithKeyLookupIsInvalid()
        {
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("DirectValuePrimitiveServiceOperation(ID='Bob')", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "DirectValuePrimitiveServiceOperation"));
        }

        [Fact]
        public void SystemQueryOptionsThatDoNotBelongInPathAreBlocked()
        {
            // TODO: Should the error message talk about $ being special? 
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("$top", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "$top"));
        }

        [Fact]
        public void BatchReferenceCallbackIsUsed()
        {
            ODataUriParser parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldygook/"), new Uri("http://gobbldygook/$42/MyPeople"));
            parser.BatchReferenceCallback = contentId =>
            {
                Assert.Equal("$42", contentId);
                return new BatchReferenceSegment(contentId, HardCodedTestModel.GetDogType(), HardCodedTestModel.GetDogsSet());
            };
            var path = parser.ParsePath();

            Assert.Equal("$42", path.FirstSegment.ShouldBeBatchReferenceSegment(HardCodedTestModel.GetDogType()).ContentId);
            path.LastSegment.ShouldBeNavigationPropertySegment(HardCodedTestModel.GetDogMyPeopleNavProp());
            Assert.Same(HardCodedTestModel.GetDogsSet(), path.FirstSegment.TranslateWith(DetermineNavigationSourceTranslator.Instance));
        }

        //[Fact(Skip = "#833: Throw exception when $value appears after a stream.")]
        //public void ValueOnEntityThatisNotMediaLinkEntryShouldThrow()
        //{
        //    // From 4.7 of the spec (http://docs.oasis-open.org/odata/odata/v4.0/odata-v4.0-part2-url-conventions.html)
        //    // Properties of type Edm.Stream already return the raw value of the media stream
        //    // and do not support appending the $value segment.
        //    Action parse = () => PathFunctionalTestsUtil.RunParsePath("Dogs(1)/$value");
        //
        //    parse.ShouldThrow<ODataException>().WithMessage("TODO");
        //}

        [Fact]
        public void ValueOnCollectionShouldThrow()
        {
            Action parse = () => PathFunctionalTestsUtil.RunParsePath("Dogs(1)/Nicknames/$value");

            parse.Throws<ODataException>(SRResources.PathParser_CannotUseValueOnCollection);
        }

        [Fact]
        public void ValueOnEntityCollectionShouldThrow()
        {
            Action parse = () => PathFunctionalTestsUtil.RunParsePath("Dogs/$value");

            parse.Throws<ODataException>(SRResources.PathParser_CannotUseValueOnCollection);
        }

        [Fact]
        public void AccessNamedStream()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Dogs(-31)/NamedStream");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetDogsSet()),
                s => s.ShouldBeSimpleKeySegment(-31),
                s => s.ShouldBePropertySegment(HardCodedTestModel.GetDogNamedStream())
            });
        }

        [Fact]
        public void PropertiesOnOpenPropertiesBecomeOpenProperties()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Paintings(-415)/OpenOne/OpenTwo/OpenThree");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPaintingsSet()),
                s => s.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", -415)),
                s => s.ShouldBeDynamicPathSegment("OpenOne"),
                s => s.ShouldBeDynamicPathSegment("OpenTwo"),
                s => s.ShouldBeDynamicPathSegment("OpenThree")
            });
        }

        [Fact]
        public void PropertyWithPeriodsInNameIsFound()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Prop.With.Periods");
            path.LastSegment.ShouldBePropertySegment(HardCodedTestModel.GetPersonPropWithPeriods());
            Assert.Null(path.NavigationSource());
        }

        [Fact]
        public void SegmentWithPeriodsOnOpenTypeIsAProperty()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Paintings(1)/Not.A.Type.Or.Operation");
            path.LastSegment.ShouldBeDynamicPathSegment("Not.A.Type.Or.Operation");
            Assert.Null(path.NavigationSource());
        }

        [Fact]
        public void SegmentsWithPeriodsAfterOpenPropertyIsAnOpenProperty()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Paintings(-415)/OpenProperty/Not.A.Type.Or.Operation");
            path.LastSegment.ShouldBeDynamicPathSegment("Not.A.Type.Or.Operation");
        }

        /// <summary>
        /// Note that in V4 we will want to change the behavior so type casts win since there are open navigations
        /// and inheritance of complex types.
        /// </summary>
        [Fact]
        public void InV3WeCreateOpenPropertiesOverTypeSegments()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Paintings(-415)/OpenProperty/Fully.Qualified.Namespace.Person");
            VerificationHelpers.VerifyPath(path, new Action<ODataPathSegment>[]
            {
                s => s.ShouldBeEntitySetSegment(HardCodedTestModel.GetPaintingsSet()),
                s => s.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", -415)),
                s => s.ShouldBeDynamicPathSegment("OpenProperty"),
                s => s.ShouldBeDynamicPathSegment("Fully.Qualified.Namespace.Person"),
            });
        }

        [Fact]
        public void UriOverloadSmokeTest()
        {
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("https://www.tomatosoup.com:1234/OData/V3/", UriKind.Absolute), new Uri("https://www.tomatosoup.com:1234/OData/V3/Dogs"));
            var path = parser.ParsePath();

            Assert.Single(path);
            path.LastSegment.ShouldBeEntitySetSegment(HardCodedTestModel.GetDogsSet());
        }

        [Fact]
        public void UriOverloadWithDifferentHostShouldBeOk()
        {
            var parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("https://www.tomatosoup.com:1234/OData/V3/", UriKind.Absolute), new Uri("https://www.differentwebsite.com:1234/OData/V3/Dogs"));
            Action parse = () => parser.ParsePath();

            parse.DoesNotThrow();
        }

        [Fact]
        public void UriOverloadWithBadUriShouldThrow()
        {
            var serviceRoot = new Uri("https://www.tomatosoup.com:1234/OData/V3/", UriKind.Absolute);
            var path = new Uri("https://www.tomatosoup.com:1234/NoData/SomethingElse/Dogs");

            var parser = new ODataUriParser(HardCodedTestModel.TestModel, serviceRoot, path);
            Action parse = () => parser.ParsePath();

            parse.Throws<ODataException>(Error.Format(SRResources.UriQueryPathParser_RequestUriDoesNotHaveTheCorrectBaseUri, path, serviceRoot));
        }

        [Fact]
        public void UriOverloadWithoutServiceRootShouldThrow()
        {
            Action parse = () => new ODataUriParser(HardCodedTestModel.TestModel, null, new Uri("https://www.tomatosoup.com:1234/OData/V3/Dogs"));

            parse.Throws<ODataException>(SRResources.UriParser_NeedServiceRootForThisOverload);
        }

        [Fact]
        public void TrailingDollarSegmentIsIgnored()
        {
            // regression test for:[UriParser] Trailing $ lost
            var serviceRoot = new Uri("https://www.blah.org/OData/");
            var path = new Uri("https://www.blah.org/OData/People/$");
            var parsedPath = new ODataUriParser(HardCodedTestModel.TestModel, serviceRoot, path).ParsePath();

            parsedPath.Single().ShouldBeEntitySetSegment(HardCodedTestModel.GetPeopleSet());
        }

        [Fact]
        public void FunctionsOnCollectionsWithParametersWork()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("People/Fully.Qualified.Namespace.AllHaveDog(inOffice=true)");
            path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetFunctionForAllHaveDogWithTwoParameters());
        }

        [Fact]
        public void CannotExplicitlyAddBindingParameterToFunction()
        {
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("People(1)/Fully.Qualified.Namespace.HasDog(person=$it)", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "Fully.Qualified.Namespace.HasDog"));
        }

        [Fact]
        public void CannotAddEntityAsBindingParameterToFunction()
        {
            // bindable functions don't require the first parameter be specified, since its already implied in the path.
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("People(1)/Fully.Qualified.Namespace.HasDog(person=People(1))", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "Fully.Qualified.Namespace.HasDog"));
        }

        [Fact]
        public void LongFunctionChain()
        {
            // in this case all I really care about is that it doesn't throw... baselining this is overkill.
            var path = PathFunctionalTestsUtil.RunParsePath("People(1)/Fully.Qualified.Namespace.AllMyFriendsDogs()/Fully.Qualified.Namespace.OwnerOfFastestDog()/MyDog/MyPeople/Fully.Qualified.Namespace.AllHaveDog(inOffice=true)");
            Assert.Equal(7, path.Count);
        }

        [Fact]
        public void FunctionBindingFailsIfParameterNameIsWronglyCased()
        {
            PathFunctionalTestsUtil.RunParseErrorPath<ODataUnrecognizedPathException>("Fully.Qualified.Namespace.HasDog(inOfFiCe=true)", Error.Format(SRResources.RequestUriProcessor_ResourceNotFound, "Fully.Qualified.Namespace.HasDog"));
        }

        [Fact]
        public void FunctioImportnWithoutBindingParameterShouldWorkInPath()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("FindMyOwner(dogsName='fido')");
            path.LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForFindMyOwner());
        }

        [Fact]
        public void GeometryAndNullParameterValuesShouldWorkInPath()
        {
            var point = GeometryPoint.Create(1, 2);
            var path = PathFunctionalTestsUtil.RunParsePath("Paintings(0)/Fully.Qualified.Namespace.GetColorAtPosition(position=geometry'" + SpatialHelpers.WriteSpatial(point) + "',includeAlpha=null)");
            var operationSegment = path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetColorAtPositionFunction());
            operationSegment.ShouldHaveConstantParameter("position", point);
            operationSegment.ShouldHaveConstantParameter("includeAlpha", (object)null);
        }

        [Fact]
        public void GeographyAndNullParameterValuesShouldWorkInPath()
        {
            var point = GeographyPoint.Create(1, 2);
            var path = PathFunctionalTestsUtil.RunParsePath("People(0)/Fully.Qualified.Namespace.GetNearbyPriorAddresses(currentLocation=geography'" + SpatialHelpers.WriteSpatial(point) + "',limit=null)");
            var operationSegment = path.LastSegment.ShouldBeOperationSegment(HardCodedTestModel.GetNearbyPriorAddressesFunction());
            operationSegment.ShouldHaveConstantParameter("currentLocation", point);
            operationSegment.ShouldHaveConstantParameter("limit", (object)null);
        }

        [Fact]
        public void ExceptionShouldThrowForInvalidParameter()
        {
            ODataUriParser parser = new ODataUriParser(HardCodedTestModel.TestModel, new Uri("http://gobbldgook/"), new Uri("http://gobbldgook/GetCoolPeople(id=test, limit=1)"));
            Action action = () => parser.ParsePath();
            action.Throws<ODataException>(Error.Format(SRResources.MetadataBinder_ParameterNotInScope, "id=test"));
        }

#region enum property in path
        [Fact]
        public void EnumPropertyOfEntity()
        {
            ODataPath path = PathFunctionalTestsUtil.RunParsePath("Pet2Set(1)/PetColorPattern");
            Assert.Equal(3, path.Count);
            List<ODataPathSegment> segments = path.ToList();
            Assert.Equal(RequestTargetKind.Enum, segments[2].TargetKind);
            Assert.Same(HardCodedTestModel.TestModel.FindType("Fully.Qualified.Namespace.ColorPattern"), segments[2].EdmType);
        }

        [Fact]
        public void EnumPropertyValueOfEntity()
        {
            ODataPath path = PathFunctionalTestsUtil.RunParsePath("Pet2Set(1)/PetColorPattern/$value");
            Assert.Equal(4, path.Count);
            List<ODataPathSegment> segments = path.ToList();
            Assert.Equal(RequestTargetKind.Enum, segments[2].TargetKind);
            Assert.Same(HardCodedTestModel.TestModel.FindType("Fully.Qualified.Namespace.ColorPattern"), segments[2].EdmType);
            Assert.Equal(RequestTargetKind.EnumValue, segments[3].TargetKind);
            Assert.Same(HardCodedTestModel.TestModel.FindType("Fully.Qualified.Namespace.ColorPattern"), segments[3].EdmType);
        }
#endregion

#region enum parameter in path
        [Fact]
        public void ParsePath_CombinedFlagNamesInFunction()
        {
            ODataPath path = PathFunctionalTestsUtil.RunParsePath("GetPetCount(colorPattern='Red, Striped')");
            var segment = Assert.IsType<OperationImportSegment>(path.LastSegment);
            var node = Assert.IsType<ConstantNode>(Assert.Single(segment.Parameters).Value);

            Assert.Equal("'Red, Striped'", node.LiteralText);
            Assert.Equal("17", Assert.IsType<ODataEnumValue>(node.Value).Value);
        }

        [Theory]
        [InlineData("['Red,Blue']", false)]
        [InlineData("[\"red, BLUE\"]", false)]
        [InlineData("['Red,Blue']", true)]
        public void ParsePath_CombinedFlagNamesAreOneCollectionItem(string argument, bool alias)
        {
            var model = new EdmModel();
            var color = new EdmEnumType("NS", "Color", isFlags: true);
            color.AddMember("Red", new EdmEnumMemberValue(1));
            color.AddMember("Blue", new EdmEnumMemberValue(2));
            model.AddElement(color);
            var function = new EdmFunction("NS", "Count", EdmCoreModel.Instance.GetInt32(false));
            function.AddParameter("colors", new EdmCollectionTypeReference(new EdmCollectionType(new EdmEnumTypeReference(color, false))));
            model.AddElement(function);
            var container = new EdmEntityContainer("NS", "Default");
            container.AddFunctionImport(function);
            model.AddElement(container);

            var uri = new Uri(alias ? $"Count(colors=@colors)?@colors={argument}" : $"Count(colors={argument})", UriKind.Relative);
            var parser = new ODataUriParser(model, uri) { Resolver = new StringAsEnumResolver { EnableCaseInsensitive = true } };
            var segment = Assert.IsType<OperationImportSegment>(parser.ParsePath().LastSegment);
            var value = alias ? parser.ParameterAliasNodes["@colors"] : Assert.Single(segment.Parameters).Value;
            var collection = Assert.IsType<CollectionConstantNode>(value);
            var item = Assert.IsType<ConstantNode>(Assert.Single(collection.Items));
            var enumValue = Assert.IsType<ODataEnumValue>(item.Value);

            Assert.Equal("NS.Color", enumValue.TypeName);
            Assert.Equal("3", enumValue.Value);
            Assert.Equal(argument, collection.LiteralText.ToString());
        }

        [Theory]
        [InlineData("Red,Unknown")]
        [InlineData("Red,blue")]
        [InlineData("Red,2")]
        [InlineData("1,2")]
        [InlineData("Red,,Blue")]
        public void ParsePath_RejectsInvalidFlagCombinations(string value)
        {
            PathFunctionalTestsUtil.RunParseErrorPath($"GetPetCount(colorPattern='{value}')",
                Error.Format(SRResources.Binder_IsNotValidEnumConstant, $"'{value}'"));
        }

        [Fact]
        public void ParsePath_NullableEnumInFunction()
        {
            ODataPath path = PathFunctionalTestsUtil.RunParsePath("GetPetCountNullable(colorPattern=Fully.Qualified.Namespace.ColorPattern'BlueYellowStriped')");
            var segment = Assert.Single(path);
            var parameter = Assert.IsType<OperationImportSegment>(segment).Parameters.Single();
            var paramNode = Assert.IsType<OperationSegmentParameter>(parameter);
            Assert.Equal("colorPattern", paramNode.Name);
            var constNode = Assert.IsType<ConstantNode>(paramNode.Value);
            var enumValue = Assert.IsType<ODataEnumValue>(constNode.Value);
            Assert.Equal("Fully.Qualified.Namespace.ColorPattern", enumValue.TypeName);
            Assert.Equal("22", enumValue.Value); // BlueYellowStriped
        }

        [Fact]
        public void ParsePath_EnumInFunction()
        {
            ODataPath path = PathFunctionalTestsUtil.RunParsePath("GetPetCount(colorPattern=Fully.Qualified.Namespace.ColorPattern'BlueYellowStriped')");
            var segment = Assert.Single(path);
            var parameter = Assert.IsType<OperationImportSegment>(segment).Parameters.Single();
            var paramNode = Assert.IsType<OperationSegmentParameter>(parameter);
            Assert.Equal("colorPattern", paramNode.Name);

            var constNode = Assert.IsType<ConstantNode>(paramNode.Value);
            var enumValue = Assert.IsType<ODataEnumValue>(constNode.Value);

            Assert.Equal("Fully.Qualified.Namespace.ColorPattern", enumValue.TypeName);
            Assert.Equal("22", enumValue.Value); // BlueYellowStriped
        }

        [Fact]
        public void ParsePath_EnumInFunction_undefined()
        {
            ODataPath path = PathFunctionalTestsUtil.RunParsePath("GetPetCount(colorPattern=Fully.Qualified.Namespace.ColorPattern'99999222')");
            var segment = Assert.Single(path);
            var parameter = Assert.IsType<OperationImportSegment>(segment).Parameters.Single();
            var paramNode = Assert.IsType<OperationSegmentParameter>(parameter);
            Assert.Equal("colorPattern", paramNode.Name);

            var constNode = Assert.IsType<ConstantNode>(paramNode.Value);
            var enumValue = Assert.IsType<ODataEnumValue>(constNode.Value);
            Assert.Equal("Fully.Qualified.Namespace.ColorPattern", enumValue.TypeName);
            Assert.Equal("99999222", enumValue.Value);
        }
#endregion

#region enum as key
        [Fact]
        public void ParsePath_EnumAsKey()
        {
            ODataPath path = PathFunctionalTestsUtil.RunParsePath("PetCategories(Fully.Qualified.Namespace.ColorPattern'BlueYellowStriped')");
            Assert.Equal(2, path.Count);
            var keyInfo = Assert.IsType<KeySegment>(path.Last()).Keys.Single();
            Assert.Equal("PetCategorysColorPattern", keyInfo.Key);

            var enumValue = Assert.IsType<ODataEnumValue>(keyInfo.Value);
            Assert.Equal("Fully.Qualified.Namespace.ColorPattern", enumValue.TypeName);
            Assert.Equal("22", enumValue.Value);
        }
#endregion

#region type definition

        [Fact]
        public void KeyOfTypeDefinitionShouldWork()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("Pet6Set(5.1)");
            path.FirstSegment.ShouldBeEntitySetSegment(HardCodedTestModel.GetPet6Set());
            path.LastSegment.ShouldBeKeySegment(new KeyValuePair<string, object>("ID", 5.1));
        }

        [Fact]
        public void KeyOfIncompatibleTypeDefinitionShouldFail()
        {
            Action action = () => PathFunctionalTestsUtil.RunParsePath("Pet6Set(ID='abc')");
            action.Throws<ODataException>(Error.Format(SRResources.BadRequest_KeyMismatch, HardCodedTestModel.GetPet6Type().FullTypeName()));
        }

        [Fact]
        public void FunctionImportWithTypeDefinitionShouldWork()
        {
            var path = PathFunctionalTestsUtil.RunParsePath("GetPet6(id=5.1)");
            path.LastSegment.ShouldBeOperationImportSegment(HardCodedTestModel.GetFunctionImportForGetPet6());
        }

        [Fact]
        public void FunctionImportWithImcompatibleTypeDefinitionShouldFail()
        {
            Action action = () => PathFunctionalTestsUtil.RunParsePath("GetPet6(id='abc')");
            action.Throws<ODataException>(Error.Format(SRResources.LiteralBinder_CannotConvertPrimitiveValue, "'abc'", "Fully.Qualified.Namespace.IdType"));
        }

#endregion
    }
}
