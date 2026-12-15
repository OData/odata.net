//---------------------------------------------------------------------
// <copyright file="ODataJsonStreamReadingTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.OData.Core;
using Microsoft.OData.Edm;
using Xunit;

namespace Microsoft.OData.Tests.Json
{
    public class ODataJsonStreamReadingTests
    {
        private string binaryString = "binaryString";
        private string stringValue = "My String Value";
        private string binaryValue = "DGJpbmFyeVN0cmluZw==";
        private string resourcePayload = "{{\"@context\":\"http://testservice/$metadata#customers/$entity\",\"id\":\"1\"{0}}}";

        // Since the model doesn't change for all test cases, let's create once for all test cases.
        private static IEdmModel Model;
        private static IEdmEntitySet CustomersEntitySet;
        static ODataJsonStreamReadingTests()
        {
            var model = new EdmModel();
            var enumType = new EdmEnumType("test", "gender");
            enumType.AddMember(new EdmEnumMember(enumType, "male", new EdmEnumMemberValue(0)));
            enumType.AddMember(new EdmEnumMember(enumType, "female", new EdmEnumMemberValue(1)));

            var customerType = new EdmEntityType("test", "customer", null, false, true);
            customerType.AddKeys(customerType.AddStructuralProperty("id", EdmPrimitiveTypeKind.String, false));
            customerType.AddStructuralProperty("name", EdmPrimitiveTypeKind.String);
            customerType.AddStructuralProperty("nickName", EdmPrimitiveTypeKind.String);
            customerType.AddStructuralProperty("age", EdmPrimitiveTypeKind.Int32, false);
            customerType.AddStructuralProperty("isMarvel", EdmPrimitiveTypeKind.Boolean, false);
            customerType.AddStructuralProperty("gender", new EdmEnumTypeReference(enumType, true));
            customerType.AddStructuralProperty("stream", EdmPrimitiveTypeKind.Stream);
            customerType.AddStructuralProperty("binaryAsStream", EdmPrimitiveTypeKind.Binary);
            customerType.AddStructuralProperty("comments", new EdmCollectionTypeReference(new EdmCollectionType(EdmCoreModel.Instance.GetString(true))));
            model.AddElement(customerType);

            var container = model.AddEntityContainer("test", "container");
            CustomersEntitySet = container.AddEntitySet("customers", customerType);
            Model = model;
        }

        [Theory]
        [InlineData(true, "", null)]
        [InlineData(false, "", null)]
        [InlineData(true, "cat", null)]
        [InlineData(false, "cat", null)]
        [InlineData(true, "cat", "dog")]
        [InlineData(false, "cat", "dog")]
        public async Task ArrayBlockRead_CompletesStreamedProperty(bool synchronous, string first, string second)
        {
            var model = new EdmModel();
            var entityType = new EdmEntityType("Test", "Item");
            entityType.AddKeys(entityType.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32, false));
            entityType.AddStructuralProperty("Text", EdmPrimitiveTypeKind.String);
            entityType.AddStructuralProperty("Text2", EdmPrimitiveTypeKind.String);
            entityType.AddStructuralProperty("Following", EdmPrimitiveTypeKind.String);
            model.AddElement(entityType);
            var container = new EdmEntityContainer("Test", "Container");
            model.AddElement(container);
            var entitySet = container.AddEntitySet("Items", entityType);
            string payload = "{\"@odata.context\":\"http://testservice/$metadata#Items/$entity\",\"Id\":1,\"Text\":\"" + first + "\"" +
                (second == null ? "" : ",\"Text2\":\"" + second + "\"") + ",\"Following\":\"done\"}";
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(payload));
            var message = new InMemoryMessage { Stream = stream };
            message.SetHeader("Content-Type", "application/json");
            var settings = new ODataMessageReaderSettings
            {
                ShouldReadPropertyAsStream = context => context.PropertyName == "Text" || context.PropertyName == "Text2"
            };
            using var messageReader = new ODataMessageReader((IODataResponseMessage)message, settings, model);
            ODataReader resourceReader = synchronous
                ? messageReader.CreateODataResourceReader(entitySet, entityType)
                : await messageReader.CreateODataResourceReaderAsync(entitySet, entityType);
            string[] expectedValues = second == null ? new[] { first } : new[] { first, second };
            int streamedProperties = 0;
            ODataResource resource = null;
            int resourceEnds = 0;

            while (synchronous ? resourceReader.Read() : await resourceReader.ReadAsync())
            {
                if (resourceReader.State == ODataReaderState.Stream)
                {
                    Assert.IsType<ODataStreamItem>(resourceReader.Item);
                    Assert.True(streamedProperties < expectedValues.Length);
                    string expected = expectedValues[streamedProperties++];
                    TextReader textReader = synchronous ? resourceReader.CreateTextReader() : await resourceReader.CreateTextReaderAsync();
                    try
                    {
                        var actual = new StringBuilder();
                        for (int position = 0; position < expected.Length; position += 2)
                        {
                            char[] buffer = { '#', '#', '#', '#' };
                            int count = await textReader.ReadBlockAsync(buffer, 1, 2);
                            Assert.Equal(Math.Min(2, expected.Length - position), count);
                            Assert.Equal('#', buffer[0]);
                            Assert.Equal('#', buffer[3]);
                            if (count < 2)
                            {
                                Assert.Equal('#', buffer[2]);
                            }

                            actual.Append(buffer, 1, count);
                        }

                        Assert.Equal(expected, actual.ToString());
                        for (int attempt = 0; attempt < 2; attempt++)
                        {
                            char[] buffer = { '#', '#', '#', '#' };
                            Assert.Equal(0, await textReader.ReadBlockAsync(buffer, 1, 2));
                            Assert.Equal("####", new string(buffer));
                        }
                    }
                    finally
                    {
                        if (synchronous)
                        {
                            textReader.Dispose();
                        }
                        else
                        {
                            await ((IAsyncDisposable)textReader).DisposeAsync();
                        }
                    }
                }
                else if (resourceReader.State == ODataReaderState.ResourceEnd)
                {
                    resource = Assert.IsType<ODataResource>(resourceReader.Item);
                    resourceEnds++;
                }
            }

            Assert.Equal(ODataReaderState.Completed, resourceReader.State);
            Assert.Equal(expectedValues.Length, streamedProperties);
            Assert.Equal(1, resourceEnds);
            Assert.NotNull(resource);
            Assert.Equal(1, resource.Properties.OfType<ODataProperty>().Single(property => property.Name == "Id").Value);
            Assert.Equal("done", resource.Properties.OfType<ODataProperty>().Single(property => property.Name == "Following").Value);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ArrayBlockRead_PreservesLargeEscapedTextAndFollowingProperty(bool synchronous)
        {
            string expected = new string('x', 65535) + "\uD83D\uDE00\"\\\r\nend";
            string payload = "{\"@odata.context\":\"http://testservice/$metadata#customers/$entity\",\"id\":\"1\",\"name\":" + System.Text.Json.JsonSerializer.Serialize(expected) + ",\"age\":7}";
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(payload));
            var message = new InMemoryMessage { Stream = stream };
            message.SetHeader("Content-Type", "application/json");
            var settings = new ODataMessageReaderSettings { ShouldReadPropertyAsStream = context => context.PropertyName == "name" };
            using var messageReader = new ODataMessageReader((IODataResponseMessage)message, settings, Model);
            ODataReader resourceReader = synchronous ? messageReader.CreateODataResourceReader(CustomersEntitySet, CustomersEntitySet.EntityType) : await messageReader.CreateODataResourceReaderAsync(CustomersEntitySet, CustomersEntitySet.EntityType);
            int streamedProperties = 0;
            int resourceEnds = 0;
            ODataResource resource = null;
            while (synchronous ? resourceReader.Read() : await resourceReader.ReadAsync())
            {
                if (resourceReader.State == ODataReaderState.Stream)
                {
                    streamedProperties++;
                    TextReader textReader = synchronous ? resourceReader.CreateTextReader() : await resourceReader.CreateTextReaderAsync();
                    try
                    {
                        var actual = new StringBuilder();
                        int count;
                        do
                        {
                            char[] buffer = Enumerable.Repeat('#', 4098).ToArray();
                            count = await textReader.ReadBlockAsync(buffer, 1, 4096);
                            Assert.InRange(count, 0, 4096);
                            Assert.Equal('#', buffer[0]);
                            Assert.All(buffer.Skip(count + 1), value => Assert.Equal('#', value));
                            actual.Append(buffer, 1, count);
                        }
                        while (count != 0);

                        Assert.Equal(expected, actual.ToString());
                        char[] eof = { '#', '#' };
                        Assert.Equal(0, await textReader.ReadBlockAsync(eof, 1, 1));
                        Assert.Equal("##", new string(eof));
                    }
                    finally
                    {
                        if (synchronous)
                        {
                            textReader.Dispose();
                        }
                        else
                        {
                            await ((IAsyncDisposable)textReader).DisposeAsync();
                        }
                    }
                }
                else if (resourceReader.State == ODataReaderState.ResourceEnd)
                {
                    resource = Assert.IsType<ODataResource>(resourceReader.Item);
                    resourceEnds++;
                }
            }

            Assert.Equal(ODataReaderState.Completed, resourceReader.State);
            Assert.Equal(1, streamedProperties);
            Assert.Equal(1, resourceEnds);
            Assert.NotNull(resource);
            Assert.Equal("1", resource.Properties.OfType<ODataProperty>().Single(property => property.Name == "id").Value);
            Assert.Equal(7, resource.Properties.OfType<ODataProperty>().Single(property => property.Name == "age").Value);
        }

        [Fact]
        public void ReadStreamPrimitivePropertyWithoutValueButWithInstanceAnnotations()
        {
            // Intentionally add 'name' property at the end of the payload.
            string payload = String.Format(resourcePayload,
                ",\"stream@Custom.ComplexAnnotation\": {\"description\":\"abc\"},\"name\":\"sam\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedPropertyCount = variant.IsRequest ? 3 : 3;
                ODataResource resource = null;
                ODataPropertyInfo nestedPropertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            nestedPropertyInfo = reader.Item as ODataPropertyInfo;
                            break;
                    }
                }

                Assert.Null(nestedPropertyInfo); // Make sure there's no extra nested property info created for stream property?
                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal("sam", properties.FirstOrDefault(p => p.Name == "name").Value);

                ODataProperty streamProperty = properties.FirstOrDefault(p => p.Name == "stream");
                Assert.NotNull(streamProperty);
                ODataInstanceAnnotation annotation = Assert.Single(streamProperty.InstanceAnnotations);
                Assert.Equal("Custom.ComplexAnnotation", annotation.Name);
                ODataResourceValue resourceValue = Assert.IsType<ODataResourceValue>(annotation.Value);
                ODataProperty descProperty = Assert.Single(resourceValue.Properties);
                Assert.Equal("description", descProperty.Name);
                Assert.Equal("abc", descProperty.Value);
            }
        }

        [Fact]
        public void ReadNonStreamPrimitivePropertyWithoutValueButWithInstanceAnnotation()
        {
            // Intentionally add 'name' property at the end of the payload.
            string payload = String.Format(resourcePayload,
                ",\"age@Custom.StartAnnotation\":123,\"age@Custom.StartAnnotation2\":true,\"name\":\"sam\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedPropertyCount = variant.IsRequest ? 3 : 4;
                ODataResource resource = null;
                ODataPropertyInfo nestedPropertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            nestedPropertyInfo = reader.Item as ODataPropertyInfo;
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal("sam", properties.FirstOrDefault(p => p.Name == "name").Value);
                Assert.NotNull(nestedPropertyInfo);
                Assert.Equal("age", nestedPropertyInfo.Name);
                Assert.Equal(2, nestedPropertyInfo.InstanceAnnotations.Count);
            }
        }

        [Fact]
        public void ReadDynamicPrimitivePropertyWithoutValueButWithInstanceAnnotation()
        {
            // Intentionally add 'name' property at the end of the payload.
            string payload = String.Format(resourcePayload,
                ",\"aDynamic1@Custom.StartAnnotation\":123,\"aDynamic2@Custom.StartAnnotation2\":false,\"name\":\"sam\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedPropertyCount = variant.IsRequest ? 2 : 3;
                ODataResource resource = null;
                ODataPropertyInfo nested1PropertyInfo = null;
                ODataPropertyInfo nested2PropertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            if (nested1PropertyInfo != null)
                            {
                                nested2PropertyInfo = reader.Item as ODataPropertyInfo;
                            }
                            else
                            {
                                nested1PropertyInfo = reader.Item as ODataPropertyInfo;
                            }
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal("sam", properties.FirstOrDefault(p => p.Name == "name").Value);
                Assert.NotNull(nested1PropertyInfo);
                Assert.Equal("aDynamic1", nested1PropertyInfo.Name);
                ODataInstanceAnnotation annotation1 = Assert.Single(nested1PropertyInfo.InstanceAnnotations);
                Assert.Equal("Custom.StartAnnotation", annotation1.Name);
                Assert.Equal(123, annotation1.Value.FromODataValue());

                Assert.NotNull(nested2PropertyInfo);
                Assert.Equal("aDynamic2", nested2PropertyInfo.Name);
                ODataInstanceAnnotation annotation2 = Assert.Single(nested2PropertyInfo.InstanceAnnotations);
                Assert.Equal("Custom.StartAnnotation2", annotation2.Name);
                Assert.Equal(false, annotation2.Value.FromODataValue());
            }
        }

        [Fact]
        public void ReadPrimitiveCollectionProperty()
        {
            string payload = String.Format(resourcePayload,
                ",\"comments\":[\"one\",\"two\",null]"
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedPropertyCount = variant.IsRequest ? 2 : 3;
                ODataResource resource = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                var comments = Assert.IsType<ODataCollectionValue>(properties.FirstOrDefault(p => p.Name == "comments").ODataValue);
                Assert.NotNull(comments);
                List<object> collection = comments.Items.ToList();
                Assert.Equal(3, collection.Count());
                Assert.Equal("one", collection[0]);
                Assert.Equal("two", collection[1]);
                Assert.Null(collection[2]);
            }
        }

        [Fact]
        public void CanReadAllNonKeyPropertiesAsStream()
        {
            string payload = String.Format(resourcePayload,
                ",\"comments\":[\"one\",\"two\",null]"
                );

            Func<ODataPropertyStreamingContext, bool> ShouldStream =
                (ODataPropertyStreamingContext context) =>
            {
                return true;
            };

            foreach (Variant variant in GetVariants(ShouldStream))
            {
                int expectedPropertyCount = variant.IsRequest ? 1 : 2;
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.Primitive:
                            Assert.Fail("Should not read as Primitive if Caller Specifies Stream");
                            break;

                        case ODataReaderState.NestedProperty:
                            Assert.Equal("id", ((ODataPropertyInfo)reader.Item).Name);
                            break;

                        case ODataReaderState.Stream:
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(3, propertyValues.Count);
                Assert.Equal("one", propertyValues[0]);
                Assert.Equal("two", propertyValues[1]);
                Assert.Equal("", propertyValues[2]);
            }
        }

        [Fact]
        public void CanStreamCollections()
        {
            string payload = String.Format(resourcePayload,
                ",\"comments\":[\"one\",\"two\",null]"
                );

            Func<ODataPropertyStreamingContext, bool> ShouldStream =
                (ODataPropertyStreamingContext context) =>
                {
                    return context.IsCollection;
                };

            foreach (Variant variant in GetVariants(ShouldStream))
            {
                int expectedPropertyCount = variant.IsRequest ? 1 : 2;
                ODataResource resource = null;
                List<object> propertyValues = new List<object>();

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.Primitive:
                            object primitive = reader.Item as ODataPrimitiveValue;
                            propertyValues.Add(primitive);
                            break;

                        case ODataReaderState.Stream:
                            Assert.Fail("Should not read as stream if caller returns false");
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(3, propertyValues.Count);
                Assert.Equal("one", ((ODataPrimitiveValue)propertyValues[0]).Value);
                Assert.Equal("two", ((ODataPrimitiveValue)propertyValues[1]).Value);
                Assert.Null(propertyValues[2]);
            }
        }

        [Fact]
        public void CanReadUntypedCollection()
        {
            string payload = String.Format(resourcePayload,
                ",\"untypedCollection@type\":\"Collection(Untyped)\"" +
                ",\"untypedCollection\":[" +
                "\"" + binaryValue + "\"" +
                ",\"" + stringValue + "\"" +
                ",\"" + stringValue + "\"" +
                ", { \"name\": \"Betty\",\"age@type\":\"#Int32\",\"age\": 18}" +
                ", { \"@type\": \"#test.customer\",\"name\": \"Betty\",\"age\": 18}" +
                ",null" +
                ",true" +
                ",false" +
                ",-10.5]"
                );

            Func<ODataPropertyStreamingContext, bool> StreamCollection =
                (ODataPropertyStreamingContext context) =>
            {
                return context.IsCollection;
            };

            Func<ODataPropertyStreamingContext, bool> StreamAll =
                (ODataPropertyStreamingContext context) =>
                {
                    return true;
                };

            Func<ODataPropertyStreamingContext, bool> StreamNone =
                (ODataPropertyStreamingContext context) =>
                {
                    return false;
                };

            foreach (Func<ODataPropertyStreamingContext, bool> ShouldStream in new Func<ODataPropertyStreamingContext, bool>[] { StreamCollection, StreamAll, StreamNone })
            {
                foreach (Variant variant in GetVariants(ShouldStream))
                {
                    int expectedPropertyCount = variant.IsRequest ? 1 : 2;
                    List<object> collectionValues = null;
                    ODataResource currentResource = null;
                    Stack<ODataResource> resources = new Stack<ODataResource>();
                    ODataPropertyInfo currentProperty = null;
                    Stack<List<ODataPropertyInfo>> nestedProperties = new Stack<List<ODataPropertyInfo>>();
                    ODataReader reader = CreateODataReader(payload, variant);

                    while (reader.Read())
                    {
                        switch (reader.State)
                        {
                            case ODataReaderState.ResourceStart:
                                currentResource = reader.Item as ODataResource;
                                if (resources.Count == 1)
                                {
                                    collectionValues.Add(reader.Item);
                                }
                                resources.Push(currentResource);
                                nestedProperties.Push(new List<ODataPropertyInfo>());

                                break;

                            case ODataReaderState.ResourceEnd:
                                currentResource = resources.Pop();
                                List<ODataPropertyInfo> properties = nestedProperties.Pop();
                                if (currentResource != null)
                                {
                                    properties.AddRange(currentResource.NonComputedProperties);
                                    currentResource.Properties = properties;
                                }
                                break;

                            case ODataReaderState.Primitive:
                                if (resources.Count == 1)
                                {
                                    ODataPrimitiveValue primitive = reader.Item as ODataPrimitiveValue;
                                    collectionValues.Add(primitive.Value);
                                }

                                break;

                            case ODataReaderState.Stream:
                                string streamValue = ReadStream(reader);
                                if (resources.Count == 1)
                                {
                                    collectionValues.Add(streamValue);
                                }
                                else if (currentProperty != null)
                                {
                                    nestedProperties.Peek().Add(new ODataProperty { Name = currentProperty.Name, Value = streamValue });
                                }
                                currentProperty = null;

                                break;

                            case ODataReaderState.NestedProperty:
                                currentProperty = reader.Item as ODataPropertyInfo;
                                break;

                            case ODataReaderState.NestedResourceInfoStart:
                                ODataNestedResourceInfo info = reader.Item as ODataNestedResourceInfo;
                                Assert.Equal("untypedCollection", info.Name);
                                Assert.Null(collectionValues);
                                collectionValues = new List<object>();
                                break;
                        }
                    }

                    Assert.NotNull(currentResource);
                    Assert.Equal(expectedPropertyCount, currentResource.Properties.Count());
                    Assert.NotNull(currentResource.Properties.FirstOrDefault(p => p.Name == "id"));
                    Assert.Equal(9, collectionValues.Count);
                    Assert.Equal(binaryValue, collectionValues[0]);
                    Assert.Equal(stringValue, collectionValues[1]);
                    Assert.Equal(stringValue, collectionValues[2]);
                    ValidateResource(collectionValues[3]);
                    ValidateResource(collectionValues[4]);
                    Assert.Equal("test.customer", ((ODataResource)collectionValues[4]).TypeName);
                    Assert.Null(collectionValues[5]);
                    Assert.Equal(true, collectionValues[6]);
                    Assert.Equal(false, collectionValues[7]);
                    Assert.Equal(-10.5m, (Decimal)collectionValues[8]);
                }
            }
        }

        private void ValidateResource(object value)
        {
            ODataResource resource = value as ODataResource;
            Assert.NotNull(resource);
            ValidateProperty(resource, "name", "Betty");
            ValidateProperty(resource, "age", 18);
        }

        private void ValidateProperty(ODataResource resource, string propertyName, object expectedValue)
        {
            ODataPropertyInfo property = resource.Properties.FirstOrDefault(p => p.Name == propertyName);

            Assert.NotNull(property);
            Assert.Equal(expectedValue, Assert.IsType<ODataProperty>(property).Value);
        }

        [Fact]
        public void NotStreamingCollectionsWorks()
        {
            int numberOfTimesCalled = 0;
            string payload = String.Format(resourcePayload,
                ",\"comments\":[\"one\",\"two\",null]" +
                ",\"name\":\"Thor\""
                );

            Func<ODataPropertyStreamingContext, bool> ShouldStream =
                (ODataPropertyStreamingContext context) =>
                {
                    numberOfTimesCalled++;
                    return !context.IsCollection;
                };

            foreach (Variant variant in GetVariants(ShouldStream))
            {
                numberOfTimesCalled = 0;
                int expectedPropertyCount = variant.IsRequest ? 2 : 3;
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();
                string currentProperty;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.Primitive:
                            Assert.Fail("Should not read as Primitive if collection not streamed");
                            break;

                        case ODataReaderState.NestedProperty:
                            ODataPropertyInfo propertyInfo = reader.Item as ODataPropertyInfo;
                            currentProperty = propertyInfo.Name;
                            Assert.NotEqual("id", propertyInfo.Name);
                            break;

                        case ODataReaderState.Stream:
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(2, numberOfTimesCalled);
                var comments = Assert.IsType<ODataCollectionValue>(properties.FirstOrDefault(p => p.Name == "comments").ODataValue);
                Assert.NotNull(comments);
                Assert.Single(propertyValues);
                Assert.Equal("Thor", propertyValues[0]);
                List<object> collection = comments.Items.ToList();
                Assert.Equal(3, collection.Count());
                Assert.Equal("one", collection[0]);
                Assert.Equal("two", collection[1]);
                Assert.Null(collection[2]);
            }
        }

        [Fact]
        public void ReadStreamProperty()
        {
            string payload = String.Format(resourcePayload,
                ",\"stream\":\"" + binaryValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();
                ODataPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.Primitive:
                            Assert.Fail("Should not read as Primitive if Caller Specifies Stream");
                            break;

                        case ODataReaderState.NestedProperty:
                            propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("stream", propertyInfo.Name);

                            break;

                        case ODataReaderState.Stream:
                            var streamInfo = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamInfo);
                            Assert.Equal(EdmPrimitiveTypeKind.None, streamInfo.PrimitiveTypeKind);
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(2, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Single(propertyValues);
                Assert.Equal(binaryValue, propertyValues[0]);
            }
        }

        [Fact]
        public void ReadUndeclaredStreamProperty()
        {
            string payload = String.Format(resourcePayload,
                ",\"undeclaredStream@type\":\"Stream\"" +
                ",\"undeclaredStream\":\"" + binaryValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedPropertyCount = variant.IsRequest ? 2 : 3;
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();
                ODataPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("undeclaredStream", propertyInfo.Name);
                            break;

                        case ODataReaderState.Stream:
                            var streamInfo = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamInfo);
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(binaryValue, Assert.Single(propertyValues));
            }
        }

        [Fact]
        public void ReadUndeclaredStreamPropertyReference()
        {
            string payload = String.Format(resourcePayload,
                ",\"undeclaredStream@mediaContentType\":\"text/plain\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedPropertyCount = variant.IsRequest ? 2 : 3;
                ODataResource resource = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            Assert.Fail("Should Not enter nested property without a value");
                            break;

                        case ODataReaderState.Stream:
                            Assert.Fail("Should Not enter stream without a value");
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                ODataStreamReferenceValue undeclaredStreamProperty = Assert.IsType<ODataStreamReferenceValue>(properties.FirstOrDefault(p => p.Name == "undeclaredStream").Value);
                Assert.NotNull(undeclaredStreamProperty);
                Assert.Equal("text/plain", undeclaredStreamProperty.ContentType);
            }
        }

        [Fact]
        public void ReadStreamPropertyWithMetadata()
        {
            string payload = String.Format(resourcePayload,
                ",\"stream@mediaContentType\":\"image/jpg\"" +
                ",\"stream\":\"" + binaryValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();
                ODataStreamPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("stream", propertyInfo.Name);
                            Assert.Equal("image/jpg", propertyInfo.ContentType);
                            break;

                        case ODataReaderState.Stream:
                            var streamInfo = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamInfo);
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(2, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(binaryValue, Assert.Single(propertyValues));
            }
        }

        [Fact]
        public void ReadTextStreamPropertyWithMetadata()
        {
            string payload = String.Format(resourcePayload,
                ",\"stream@mediaContentType\":\"text/plain\"" +
                ",\"stream\":\"" + binaryValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();
                ODataStreamPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("stream", propertyInfo.Name);
                            Assert.Equal("text/plain", propertyInfo.ContentType);
                            break;

                        case ODataReaderState.Stream:
                            var streamInfo = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamInfo);
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(2, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(binaryValue, Assert.Single(propertyValues));
            }
        }

        [Fact]
        public void ReadXmlStreamPropertyWithMetadata()
        {
            string xmlValue = @"<Outer><Element>123</Element></Outer>";
            string payload = String.Format(resourcePayload,
                ",\"stream@mediaContentType\":\"application/xml\"" +
                ",\"stream\":\"" + xmlValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();
                ODataStreamPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("stream", propertyInfo.Name);
                            Assert.Equal("application/xml", propertyInfo.ContentType);
                            break;

                        case ODataReaderState.Stream:
                            var streamInfo = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamInfo);
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(2, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(xmlValue, Assert.Single(propertyValues));
            }
        }

        [Fact]
        public void ReadUndeclaredStreamPropertyWithMetadata()
        {
            string payload = String.Format(resourcePayload,
                ",\"undeclaredStream@mediaContentType\":\"image/jpg\"" +
                ",\"undeclaredStream\":\"" + binaryValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedCount = variant.IsRequest ? 2 : 3;
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();
                ODataStreamPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("undeclaredStream", propertyInfo.Name);
                            Assert.Equal("image/jpg", propertyInfo.ContentType);
                            break;

                        case ODataReaderState.Stream:
                            var streamInfo = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamInfo);
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedCount, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(binaryValue, Assert.Single(propertyValues));
            }
        }

        [Fact]
        public void ReadUndeclaredTextStreamPropertyWithMetadata()
        {
            string payload = String.Format(resourcePayload,
                ",\"undeclaredStream@mediaContentType\":\"text/plain\"" +
                ",\"undeclaredStream\":\"" + binaryValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedCount = variant.IsRequest ? 2 : 3;
                ODataResource resource = null;
                List<string> propertyValues = new List<string>();
                ODataStreamPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("undeclaredStream", propertyInfo.Name);
                            Assert.Equal("text/plain", propertyInfo.ContentType);
                            break;

                        case ODataReaderState.Stream:
                            var streamInfo = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamInfo);
                            propertyValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedCount, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(binaryValue, Assert.Single(propertyValues));
            }
        }

        [Fact]
        public void ReadStreamPropertyAsJson()
        {
            string jsonString = "{\"stringProp\":\"string\",\"numProp\":-10.5,\"boolProp\":true,\"arrayProp\":[\"value1\",-10.5,false]}";
            string payload = String.Format(resourcePayload,
                ",\"stream@mediaContentType\":\"application/json\"" +
                ",\"stream\":" + jsonString);

            foreach (Variant variant in GetVariants(null, false))
            {
                ODataResource resource = null;
                string jsonStream = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            ODataStreamPropertyInfo propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("stream", propertyInfo.Name);
                            break;

                        case ODataReaderState.Stream:
                            var streamValue = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamValue);
                            Assert.Equal("application/json", streamValue.ContentType);
                            using (TextReader textReader = reader.CreateTextReader())
                            {
                                jsonStream = textReader.ReadToEnd();
                            }
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(2, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                ODataStreamReferenceValue streamReference = Assert.IsType<ODataStreamReferenceValue>(properties.FirstOrDefault(p => p.Name == "stream").Value);
                Assert.NotNull(streamReference);
                Assert.Equal("application/json", streamReference.ContentType);
                Assert.Equal(jsonString, jsonStream);
            }
        }

        [Fact]
        public void ReadUndeclaredPropertyAsJson()
        {
            string jsonString = "{\"stringProp\":\"string\",\"numProp\":-10.5,\"boolProp\":true,\"arrayProp\":[\"value1\",-10.5,false]}";

            string payload = String.Format(resourcePayload,
                ",\"jsonStream@mediaContentType\":\"application/json\"" +
                ",\"jsonStream\":" + jsonString
                );

            foreach (Variant variant in GetVariants(null, false))
            {
                ODataResource resource = null;
                int expectedCount = variant.IsRequest ? 2 : 3;
                string jsonStream = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            ODataPropertyInfo propertyInfo = reader.Item as ODataStreamPropertyInfo;
                            Assert.NotNull(propertyInfo);
                            Assert.Equal("jsonStream", propertyInfo.Name);
                            break;

                        case ODataReaderState.Stream:
                            var streamInfo = reader.Item as ODataStreamItem;
                            Assert.NotNull(streamInfo);
                            Assert.Equal("application/json", streamInfo.ContentType);
                            using (TextReader textReader = reader.CreateTextReader())
                            {
                                jsonStream = textReader.ReadToEnd();
                            }
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                ODataStreamReferenceValue streamReference = Assert.IsType<ODataStreamReferenceValue>(properties.FirstOrDefault(p => p.Name == "jsonStream").Value);
                Assert.NotNull(streamReference);
                Assert.Equal("application/json", streamReference.ContentType);
                Assert.Equal(jsonString, jsonStream);
            }
        }

        [Fact]
        public void CannotReadPartialStream()
        {
            string payload = String.Format(resourcePayload,
                ",\"stream\":\"" + binaryValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                Action readPartialStream = () =>
                {
                    ODataResource resource = null;
                    List<object> propertyValues = new List<object>();

                    ODataReader reader = CreateODataReader(payload, variant);
                    while (reader.Read())
                    {
                        switch (reader.State)
                        {
                            case ODataReaderState.ResourceStart:
                                resource = reader.Item as ODataResource;
                                break;

                            case ODataReaderState.Stream:
                                ODataStreamItem stream = reader.Item as ODataStreamItem;
                                propertyValues.Add(ReadPartialStream(reader));
                                break;
                        }
                    }
                };

                readPartialStream.Throws<ODataException>(SRResources.ODataReaderCore_ReadCalledWithOpenStream);
            }
        }

        [Fact]
        public void CannotIgnoreInlineStream()
        {
            string payload = String.Format(resourcePayload,
                ",\"stream\":\"" + binaryValue + "\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                Action readPartialStream = () =>
                {
                    ODataResource resource = null;
                    List<object> propertyValues = new List<object>();

                    ODataReader reader = CreateODataReader(payload, variant);
                    while (reader.Read())
                    {
                        switch (reader.State)
                        {
                            case ODataReaderState.ResourceStart:
                                resource = reader.Item as ODataResource;
                                break;

                            case ODataReaderState.Stream:
                                // Don't read the stream
                                break;
                        }
                    }
                };

                readPartialStream.Throws<ODataException>(SRResources.ODataReaderCore_ReadCalledWithOpenStream);
            }
        }

        [Fact]
        public void CanIgnoreStreamReference()
        {
            string payload = String.Format(resourcePayload,
                ",\"stream@mediaContentType\":\"text/plain\""
                );

            foreach (Variant variant in GetVariants(null))
            {
                ODataResource resource = null;
                List<object> propertyValues = new List<object>();

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.Stream:
                            // Don't read the stream
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(2, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                ODataStreamReferenceValue propertyInfo = Assert.IsType<ODataStreamReferenceValue>(properties.FirstOrDefault(p => p.Name == "stream").Value);
                Assert.NotNull(propertyInfo);
                Assert.Equal("text/plain", propertyInfo.ContentType);
            }
        }

        [Fact]
        public void ReadStreamCollection()
        {
            string payload = String.Format(resourcePayload,
                ",\"streamCollection@type\":\"Collection(Stream)\"" +
                ",\"streamCollection\":[\"" + binaryValue + "\",\"" + binaryValue + "\"]"
                );

            foreach (Variant variant in GetVariants(null))
            {
                int expectedPropertyCount = variant.IsRequest ? 1 : 2;
                ODataResource resource = null;
                List<string> streamValues = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedResourceInfoStart:
                            ODataNestedResourceInfo nestedInfo = reader.Item as ODataNestedResourceInfo;
                            Assert.Equal("streamCollection", nestedInfo.Name);
                            Assert.Null(streamValues);
                            streamValues = new List<string>();
                            break;

                        case ODataReaderState.Stream:
                            streamValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.NotNull(streamValues);
                Assert.Equal(2, streamValues.Count);
                Assert.Equal(binaryString, streamValues[0]);
                Assert.Equal(binaryString, streamValues[1]);
            }
        }

        [Fact]
        public void ReadStringPropertyAsStream()
        {
            string payload = String.Format(resourcePayload,
                ",\"name\":\"Thor\""
                );

            Func<ODataPropertyStreamingContext, bool> ShouldStream =
                (ODataPropertyStreamingContext context) =>
                {
                    return context.PropertyName == "name";
                };

            foreach (Variant variant in GetVariants(ShouldStream))
            {
                int expectedPropertyCount = variant.IsRequest ? 1 : 2;
                ODataResource resource = null;
                List<string> streamValues = new List<string>();
                ODataPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            Assert.Null(propertyInfo);
                            propertyInfo = reader.Item as ODataPropertyInfo;
                            break;

                        case ODataReaderState.Stream:
                            streamValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal("name", propertyInfo.Name);
                Assert.Equal(EdmPrimitiveTypeKind.String, propertyInfo.PrimitiveTypeKind);
                Assert.NotNull(streamValues);
                Assert.Equal("Thor", Assert.Single(streamValues));
            }
        }

        [Fact]
        public void CanReadStringAndBinaryPropertiesIndividually()
        {
            string payload = String.Format(resourcePayload,
                ",\"name\":\"Thor\"" +
                ",\"isMarvel\":true" +
                ",\"nickName\":null" +
                ",\"gender\":\"male\"" +
                ",\"age\":4000"
                );

            Func<ODataPropertyStreamingContext, bool> ShouldStream =
                (ODataPropertyStreamingContext context) =>
                {
                    return true;
                };

            foreach (Variant variant in GetVariants(ShouldStream))
            {
                int expectedPropertyCount = variant.IsRequest ? 4 : 5;
                ODataResource resource = null;
                List<object> propertyValues = new List<object>();

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.Stream:
                            propertyValues.Add(ReadStream(reader));
                            break;

                        case ODataReaderState.Primitive:
                            var primitive = reader.Item as ODataPrimitiveValue;
                            propertyValues.Add(primitive.Value);
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>();
                Assert.NotNull(properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal(true, properties.FirstOrDefault(p => p.Name == "isMarvel").Value);
                Assert.Equal("male", ((ODataEnumValue)properties.FirstOrDefault(p => p.Name == "gender").Value).Value);
                Assert.Equal(4000, properties.FirstOrDefault(p => p.Name == "age").Value);
                Assert.Equal(2, propertyValues.Count);
                Assert.Equal("Thor", propertyValues[0]);
                Assert.Equal("", propertyValues[1]);
            }
        }

        [Fact]
        public void ReadBinaryPropertyAsStream()
        {
            string payload = String.Format(resourcePayload,
                ",\"binaryAsStream\":\"" + binaryValue + "\""
                );

            Func<ODataPropertyStreamingContext, bool> ShouldStream =
                (ODataPropertyStreamingContext context) =>
                {
                    return context.PrimitiveType != null && context.PrimitiveType.IsBinary();
                };

            foreach (Variant variant in GetVariants(ShouldStream))
            {
                int expectedPropertyCount = variant.IsRequest ? 1 : 2;
                ODataResource resource = null;
                List<string> streamValues = new List<string>();
                ODataPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            Assert.Null(propertyInfo);
                            propertyInfo = reader.Item as ODataPropertyInfo;
                            break;

                        case ODataReaderState.Stream:
                            streamValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                Assert.NotNull(resource.Properties.FirstOrDefault(p => p.Name == "id"));
                Assert.Equal("binaryAsStream", propertyInfo.Name);
                Assert.Equal(EdmPrimitiveTypeKind.Binary, propertyInfo.PrimitiveTypeKind);
                Assert.NotNull(streamValues);
                Assert.Equal(binaryString, Assert.Single(streamValues));
            }
        }

        [Fact]
        public void ReadDynamicPropertyWithCustomAnnotationAsStream()
        {
            string payload = String.Format(resourcePayload,
                ",\"largeField@odata.type\":\"#Edm.String\"," +
                "\"largeField@is.Large\":true," +
                "\"largeField\":\"This is a large string value that should be streamed\""
                );

            Func<ODataPropertyStreamingContext, bool> ShouldStream = (ODataPropertyStreamingContext context) =>
            {
                // Check if the property has a custom annotation
                foreach (var annotation in context.CustomPropertyAnnotations)
                {
                    if (annotation.Key == "is.Large" && annotation.Value is bool isLarge && isLarge)
                    {
                        return true;
                    }
                }

                return false;
            };

            foreach (Variant variant in GetVariants(ShouldStream))
            {
                int expectedPropertyCount = variant.IsRequest ? 1 : 2;
                ODataResource resource = null;
                List<string> streamValues = new List<string>();
                ODataPropertyInfo propertyInfo = null;

                ODataReader reader = CreateODataReader(payload, variant);
                while (reader.Read())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            Assert.Null(propertyInfo);
                            propertyInfo = reader.Item as ODataPropertyInfo;
                            break;

                        case ODataReaderState.Stream:
                            streamValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>().ToArray();
                Assert.Equal("id", properties[0].Name);
                Assert.Equal("largeField", propertyInfo.Name);
                Assert.Equal(EdmPrimitiveTypeKind.String, propertyInfo.PrimitiveTypeKind);
                Assert.NotNull(streamValues);
                Assert.Equal("This is a large string value that should be streamed", Assert.Single(streamValues));
            }
        }

        [Fact]
        public async Task ReadDynamicPropertyWithCustomAnnotationAsStreamAsync()
        {
            string payload = String.Format(resourcePayload,
                ",\"largeField@odata.type\":\"#Edm.String\"," +
                "\"largeField@is.Large\":true," +
                "\"largeField\":\"This is a large string value that should be streamed\""
                );

            Func<ODataPropertyStreamingContext, bool> ShouldStream = (ODataPropertyStreamingContext context) =>
            {
                // Check if the property has a custom annotation
                foreach (var annotation in context.CustomPropertyAnnotations)
                {
                    if (annotation.Key == "is.Large" && annotation.Value is bool isLarge && isLarge)
                    {
                        return true;
                    }
                }

                return false;
            };

            foreach (Variant variant in GetVariants(ShouldStream))
            {
                int expectedPropertyCount = variant.IsRequest ? 1 : 2;
                ODataResource resource = null;
                List<string> streamValues = new List<string>();
                ODataPropertyInfo propertyInfo = null;

                ODataReader reader = await CreateODataReaderAsync(payload, variant);
                while (await reader.ReadAsync())
                {
                    switch (reader.State)
                    {
                        case ODataReaderState.ResourceStart:
                            resource = reader.Item as ODataResource;
                            break;

                        case ODataReaderState.NestedProperty:
                            Assert.Null(propertyInfo);
                            propertyInfo = reader.Item as ODataPropertyInfo;
                            break;

                        case ODataReaderState.Stream:
                            streamValues.Add(ReadStream(reader));
                            break;
                    }
                }

                Assert.NotNull(resource);
                Assert.Equal(expectedPropertyCount, resource.Properties.Count());
                var properties = resource.Properties.OfType<ODataProperty>().ToArray();
                Assert.Equal("id", properties[0].Name);
                Assert.Equal("largeField", propertyInfo.Name);
                Assert.Equal(EdmPrimitiveTypeKind.String, propertyInfo.PrimitiveTypeKind);
                Assert.NotNull(streamValues);
                Assert.Equal("This is a large string value that should be streamed", Assert.Single(streamValues));
            }
        }

        [Fact]
        public void CannotSkipStreamProperties()
        {
            string payload = String.Format(resourcePayload,
             ",\"name\":\"Thor\""
             );

            Func<ODataPropertyStreamingContext, bool> ShouldStream =
                (ODataPropertyStreamingContext context) =>
                {
                    return true;
                };


            foreach (Variant variant in GetVariants(ShouldStream))
            {
                Action action = () =>
                {
                    ODataReader reader = CreateODataReader(payload, variant);
                    while (reader.Read())
                    {
                    }
                };

                action.Throws<ODataException>(SRResources.ODataReaderCore_ReadCalledWithOpenStream);
            }
        }


        #region Helpers
        private class Variant
        {
            public string Description;
            public ODataVersion Version;
            public MetadataLevel MetadataLevel;
            public ODataMessageReaderSettings Settings;
            public bool IsRequest;
            public bool IsStreaming;
        }

        private enum MetadataLevel
        {
            None,
            Minimal,
            Full
        }

        private static IEnumerable<Variant> GetVariants(Func<ODataPropertyStreamingContext, bool> readAsStream, bool includeUnordered = true)
        {
            List<Variant> variants = new List<Variant>();
            foreach (ODataVersion version in new ODataVersion[] { ODataVersion.V4, ODataVersion.V401 })
            {
                foreach (MetadataLevel level in new MetadataLevel[]
                {
                    MetadataLevel.None,
                    MetadataLevel.Minimal,
                    MetadataLevel.Full
                })
                {
                    foreach (bool isRequest in new bool[] { true, false })
                    {
                        foreach (bool isStreaming in includeUnordered ? new bool[] { true, false } : new bool[] { true})
                        {
                            variants.Add(new Variant
                            {
                                Description = String.Format("ODataVersion={0}, MetadataLevel={1}, isRequest={2}, Streaming={3}",
                                    version.ToString(),
                                    level.ToString(),
                                    isRequest ? "true" : "false",
                                    isStreaming ? "true" : "false"),
                                MetadataLevel = level,
                                Settings = new ODataMessageReaderSettings
                                {
                                    Version = version,
                                    ReadUntypedAsString = false,
                                    ShouldReadPropertyAsStream = readAsStream,
                                    ShouldIncludeAnnotation = ODataUtils.CreateAnnotationFilter("*")
                                },
                                IsRequest = isRequest,
                                IsStreaming = isStreaming,
                                Version = version,
                            });
                        }
                    }
                }
            }

            return variants;
        }

        private static IDictionary<string, string> AnnotationPrefixes = new Dictionary<string, string>
        {
            { "@context", "@odata.context" },
            { "@type", "@odata.type" },
            { "@mediaContentType", "@odata.mediaContentType" }
        };

        private static ODataReader CreateODataReader(string payload, Variant variant)
        {
            if (variant.Version < ODataVersion.V401)
            {
                foreach (var item in AnnotationPrefixes)
                {
                    payload = payload.Replace(item.Key, item.Value);
                }
            }

            var stream = new MemoryStream();
            StreamWriter writer = new StreamWriter(stream);
            writer.Write(payload);
            writer.Flush();
            stream.Position = 0;

            ODataMessageReader messageReader;

            if (variant.IsRequest)
            {
                IODataRequestMessage requestMessage = new InMemoryMessage { Stream = stream };
                if (variant.IsStreaming)
                {
                    requestMessage.SetHeader("Content-Type", "application/json;odata.streaming=true");
                }
                messageReader = new ODataMessageReader(requestMessage, variant.Settings, Model);
            }
            else
            {
                IODataResponseMessage responseMessage = new InMemoryMessage { Stream = stream };
                if (variant.IsStreaming)
                {
                    responseMessage.SetHeader("Content-Type", "application/json;odata.streaming=true");
                }
                    messageReader = new ODataMessageReader(responseMessage, variant.Settings, Model);
            }

            ODataReader reader = messageReader.CreateODataResourceReader(CustomersEntitySet, CustomersEntitySet.EntityType);
            return reader;
        }

        private Task<ODataReader> CreateODataReaderAsync(string payload, Variant variant)
        {
            if (variant.Version < ODataVersion.V401)
            {
                foreach (var item in AnnotationPrefixes)
                {
                    payload = payload.Replace(item.Key, item.Value);
                }
            }

            var stream = new MemoryStream();
            StreamWriter writer = new StreamWriter(stream);
            writer.Write(payload);
            writer.Flush();
            stream.Position = 0;

            ODataMessageReader messageReader;

            if (variant.IsRequest)
            {
                IODataRequestMessage requestMessage = new InMemoryMessage { Stream = stream };
                if (variant.IsStreaming)
                {
                    requestMessage.SetHeader("Content-Type", "application/json;odata.streaming=true");
                }
                messageReader = new ODataMessageReader(requestMessage, variant.Settings, Model);
            }
            else
            {
                IODataResponseMessage responseMessage = new InMemoryMessage { Stream = stream };
                if (variant.IsStreaming)
                {
                    responseMessage.SetHeader("Content-Type", "application/json;odata.streaming=true");
                }
                messageReader = new ODataMessageReader(responseMessage, variant.Settings, Model);
            }

            return messageReader.CreateODataResourceReaderAsync(CustomersEntitySet, CustomersEntitySet.EntityType);
        }

        private static string ReadStream(ODataReader reader)
        {
            ODataStreamItem streamValue = reader.Item as ODataStreamItem;
            Assert.NotNull(streamValue);
            string result;
            if (streamValue.PrimitiveTypeKind == EdmPrimitiveTypeKind.String ||
                streamValue.PrimitiveTypeKind == EdmPrimitiveTypeKind.None)
            {
                using (TextReader textReader = reader.CreateTextReader())
                {
                    result = textReader.ReadToEnd();
                }
            }
            else
            {
                using (Stream stream = reader.CreateReadStream())
                {
                    result = new BinaryReader(stream).ReadString();
                }
            }

            return result;
        }

        private async Task<string> ReadStreamAsync(ODataReader reader)
        {
            ODataStreamItem streamValue = reader.Item as ODataStreamItem;
            Assert.NotNull(streamValue);
            string result;
            if (streamValue.PrimitiveTypeKind == EdmPrimitiveTypeKind.String ||
                streamValue.PrimitiveTypeKind == EdmPrimitiveTypeKind.None)
            {
                using (TextReader textReader = await reader.CreateTextReaderAsync())
                {
                    result = await textReader.ReadToEndAsync();
                }
            }
            else
            {
                using (Stream stream = await reader.CreateReadStreamAsync())
                {
                    result = new BinaryReader(stream).ReadString();
                }
            }

            return result;
        }

        private static string ReadPartialStream(ODataReader reader)
        {
            ODataStreamItem streamValue = reader.Item as ODataStreamItem;
            Assert.NotNull(streamValue);
            if (streamValue.PrimitiveTypeKind == EdmPrimitiveTypeKind.String)
            {
                TextReader textReader = reader.CreateTextReader();
                {
                    // read a single character
                    textReader.Read();
                }
            }
            else
            {
                Stream stream = reader.CreateReadStream();
                {
                    stream.Read(new byte[2],0,2);
                }
            }

            return "partialStream";
        }

        #endregion Helpers
    }
}
