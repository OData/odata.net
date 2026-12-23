//---------------------------------------------------------------------
// <copyright file="MetadataTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Net;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.E2E.TestCommon.Common;
using Microsoft.OData.Edm;
using Microsoft.OData.Edm.Csdl;
using Microsoft.OData.Edm.Vocabularies;

namespace Microsoft.OData.Core.E2E.Tests.MetadataTests;

public class MetadataTests : EndToEndTestBase<MetadataTests.TestsStartup>
{
    private const string FailResponseHeader = "Test-Fail-Response";
    private const string FailResponseMessage = "The response stream failed.";

    public class TestsStartup : TestStartupBase
    {
        public override void Configure(IApplicationBuilder app, IWebHostEnvironment env)
        {
            IEdmModel model = GetEdmModel();

            app.Map("/odata/$metadata", metadata => metadata.Run(async context =>
            {
                context.Response.ContentType = "application/xml";
                bool failResponse = context.Request.Headers.ContainsKey(FailResponseHeader);
                Stream body = failResponse ? new FailAfterFirstWriteStream(context.Response.Body) : context.Response.Body;

                await using var writer = new ODataMessageWriter(new TestStreamResponseMessage(body), new ODataMessageWriterSettings(), model);
                await writer.WriteMetadataDocumentAsync();
            }));
        }
    }

    public MetadataTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
        Factory.Server.AllowSynchronousIO = false;
    }

    [Fact]
    public async Task Metadata_ReturnsCompleteResponse_WithSynchronousWritesDisabled()
    {
        // Act & Assert
        await RequestAndVerifyCompleteMetadataAsync();
    }

    [Fact]
    public async Task Metadata_NextRequestWorks_AfterWriteFailure()
    {
        // Arrange
        using var request = new HttpRequestMessage(HttpMethod.Get, "odata/$metadata");
        request.Headers.Add(FailResponseHeader, "true");

        // Act
        using HttpResponseMessage response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        // Assert
        // The first part was already sent when the write failed, so the failure is only visible when reading the body.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        HttpRequestException exception = await Assert.ThrowsAsync<HttpRequestException>(() => response.Content.ReadAsStringAsync());
        Assert.Equal(FailResponseMessage, exception.GetBaseException().Message);

        // The next request gets a new response stream and must return the complete metadata.
        await RequestAndVerifyCompleteMetadataAsync();
    }

    private async Task RequestAndVerifyCompleteMetadataAsync()
    {
        using HttpResponseMessage response = await Client.GetAsync("odata/$metadata", HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        XDocument document = XDocument.Parse(await response.Content.ReadAsStringAsync());
        XNamespace edm = "http://docs.oasis-open.org/odata/ns/edm";
        Assert.Equal(1000, document.Descendants(edm + "Record").Count());
    }

    private static IEdmModel GetEdmModel()
    {
        var model = new EdmModel();
        var customer = new EdmEntityType("NS", "Customer");
        customer.AddKeys(customer.AddStructuralProperty("Id", EdmPrimitiveTypeKind.Int32, false));
        model.AddElement(customer);
        model.AddElement(new EdmEntityContainer("NS", "Container"));
        var term = new EdmTerm("NS", "Term", EdmCoreModel.Instance.GetUntyped());
        model.AddElement(term);

        // Large enough to fill the write buffers several times.
        var records = Enumerable.Range(0, 1000).Select(i => new EdmRecordExpression(new EdmPropertyConstructor("Property", new EdmStringConstant(new string('x', 1000)))));
        var annotation = new EdmVocabularyAnnotation(customer, term, new EdmCollectionExpression(records));
        annotation.SetSerializationLocation(model, EdmVocabularyAnnotationSerializationLocation.Inline);
        model.SetVocabularyAnnotation(annotation);

        return model;
    }

    private sealed class FailAfterFirstWriteStream : MemoryStream
    {
        private readonly Stream _responseBody;
        private bool _hasWritten;

        public FailAfterFirstWriteStream(Stream responseBody)
        {
            _responseBody = responseBody;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_hasWritten)
            {
                throw new IOException(FailResponseMessage);
            }

            _hasWritten = true;
            await _responseBody.WriteAsync(buffer, cancellationToken);
            await _responseBody.FlushAsync(cancellationToken);
        }
    }
}
