//---------------------------------------------------------------------
// <copyright file="TextReaderBlockReadingTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.E2E.TestCommon.Common;
using Microsoft.OData.Edm;

namespace Microsoft.OData.Core.E2E.Tests.Streaming;

public class TextReaderBlockReadingTests
{
    [Theory]
    [InlineData(true, "", null)]
    [InlineData(false, "", null)]
    [InlineData(true, "cat", null)]
    [InlineData(false, "cat", null)]
    [InlineData(true, "cat", "dog")]
    [InlineData(false, "cat", "dog")]
    public async Task StreamedText_ArrayBlockReadCompletes(bool synchronous, string first, string? second)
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
        byte[] responseBytes = Encoding.UTF8.GetBytes(payload);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        await using var application = builder.Build();
        application.MapGet("/streaming/block-text", async context =>
        {
            context.Response.ContentType = "application/json";
            context.Response.ContentLength = responseBytes.Length;
            await context.Response.Body.WriteAsync(responseBytes, context.RequestAborted);
        });

        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await application.StartAsync(lifetime.Token);
            var server = application.Services.GetRequiredService<IServer>();
            var addresses = server.Features.Get<IServerAddressesFeature>();
            Assert.NotNull(addresses);
            string address = Assert.Single(addresses.Addresses);
            var baseUri = new Uri(address);
            Assert.True(baseUri.IsLoopback);
            Assert.NotEqual(0, baseUri.Port);
            using var client = new HttpClient { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(15) };
            using var response = await client.GetAsync("/streaming/block-text", HttpCompletionOption.ResponseHeadersRead, lifetime.Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal((long)responseBytes.Length, response.Content.Headers.ContentLength);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.Empty(response.Content.Headers.ContentType!.Parameters);

            var message = new TestHttpClientResponseMessage(response);
            var settings = new ODataMessageReaderSettings
            {
                ShouldReadPropertyAsStream = context => context.PropertyName == "Text" || context.PropertyName == "Text2"
            };
            using var messageReader = new ODataMessageReader(message, settings, model);
            ODataReader resourceReader = synchronous
                ? messageReader.CreateODataResourceReader(entitySet, entityType)
                : await messageReader.CreateODataResourceReaderAsync(entitySet, entityType).WaitAsync(lifetime.Token);
            string[] expectedValues = second == null ? new[] { first } : new[] { first, second };
            int streamedProperties = 0;
            var resources = new List<ODataResource>();

            while (synchronous ? resourceReader.Read() : await resourceReader.ReadAsync().WaitAsync(lifetime.Token))
            {
                lifetime.Token.ThrowIfCancellationRequested();
                if (resourceReader.State == ODataReaderState.Stream)
                {
                    Assert.IsType<ODataStreamItem>(resourceReader.Item);
                    Assert.True(streamedProperties < expectedValues.Length);
                    string expected = expectedValues[streamedProperties++];
                    using TextReader textReader = synchronous ? resourceReader.CreateTextReader() : await resourceReader.CreateTextReaderAsync().WaitAsync(lifetime.Token);
                    var actual = new StringBuilder();
                    for (int position = 0; position < expected.Length; position += 2)
                    {
                        char[] buffer = { '#', '#', '#', '#' };
                        int count = await textReader.ReadBlockAsync(buffer, 1, 2).WaitAsync(lifetime.Token);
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
                    char[] eofBuffer = { '#', '#', '#', '#' };
                    Assert.Equal(0, await textReader.ReadBlockAsync(eofBuffer, 1, 2).WaitAsync(lifetime.Token));
                    Assert.Equal("####", new string(eofBuffer));
                    Assert.Equal(0, await textReader.ReadBlockAsync(eofBuffer, 1, 2).WaitAsync(lifetime.Token));
                    Assert.Equal("####", new string(eofBuffer));
                }
                else if (resourceReader.State == ODataReaderState.ResourceEnd)
                {
                    resources.Add(Assert.IsType<ODataResource>(resourceReader.Item));
                }
            }

            Assert.Equal(ODataReaderState.Completed, resourceReader.State);
            Assert.Equal(expectedValues.Length, streamedProperties);
            Dictionary<string, object> properties = Assert.Single(resources).Properties.OfType<ODataProperty>().ToDictionary(property => property.Name, property => property.Value);
            Assert.Equal(1, properties["Id"]);
            Assert.Equal("done", properties["Following"]);
        }
        finally
        {
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await application.StopAsync(shutdown.Token);
        }
    }
}
