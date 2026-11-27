//---------------------------------------------------------------------
// <copyright file="JsonValueReadingTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OData;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OData.E2E.TestCommon;
using Microsoft.OData.E2E.TestCommon.Common;

namespace Microsoft.OData.Core.E2E.Tests.JsonValueReading;

public class JsonValueReadingTests : EndToEndTestBase<JsonValueReadingTests.TestsStartup>
{
    public class TestsStartup : TestStartupBase
    {
        public override void ConfigureServices(IServiceCollection services)
        {
            services.ConfigureControllers(typeof(JsonValueReadingController));
            services.AddControllers().AddOData();
        }
    }

    public JsonValueReadingTests(TestWebApplicationFactory<TestsStartup> fixture) : base(fixture)
    {
    }

    [Theory]
    [InlineData(false, 0, "null")]
    [InlineData(true, 0, "null")]
    [InlineData(false, 1, "null")]
    [InlineData(true, 1, "null")]
    [InlineData(false, 2, "null")]
    [InlineData(true, 2, "null")]
    [InlineData(false, 16, "null")]
    [InlineData(true, 16, "null")]
    [InlineData(false, 0, "object")]
    [InlineData(true, 0, "object")]
    [InlineData(false, 0, "array")]
    [InlineData(true, 0, "array")]
    public async Task ReadError_ConsumesNestedValuesFromHttpResponses(bool asynchronous, int depth, string leaf)
    {
        using var request = new TestHttpClientRequestMessage(new Uri(Client.BaseAddress!, $"json-values/errors/{depth}?leaf={leaf}"), Client);
        var response = await request.GetResponseAsync();
        using var reader = new ODataMessageReader(response, new ODataMessageReaderSettings());

        var error = asynchronous ? await reader.ReadErrorAsync() : reader.ReadError();

        Assert.Equal("example", error.Code);
        Assert.Equal("message", error.Message);
        Assert.NotNull(error.InnerError);
        ODataValue value = error.InnerError.Properties["payload"];
        for (int index = depth - 1; index >= 0; index--)
        {
            if (index % 2 == 0)
            {
                var property = Assert.Single(Assert.IsType<ODataResourceValue>(value).Properties);
                Assert.Equal("value", property.Name);
                value = property.ODataValue;
            }
            else
            {
                value = Assert.IsAssignableFrom<ODataValue>(Assert.Single(Assert.IsType<ODataCollectionValue>(value).Items));
            }
        }

        if (leaf == "object")
        {
            Assert.Empty(Assert.IsType<ODataResourceValue>(value).Properties);
        }
        else if (leaf == "array")
        {
            Assert.Empty(Assert.IsType<ODataCollectionValue>(value).Items);
        }
        else
        {
            Assert.IsType<ODataNullValue>(value);
        }

        Assert.Equal("complete", Assert.IsType<ODataPrimitiveValue>(error.InnerError.Properties["after"]).Value);
    }

    [Theory]
    [InlineData(false, 3, 1, "null", false)]
    [InlineData(true, 3, 1, "null", false)]
    [InlineData(false, 3, 2, "null", false)]
    [InlineData(true, 3, 2, "null", false)]
    [InlineData(false, 3, 3, "null", true)]
    [InlineData(true, 3, 3, "null", true)]
    [InlineData(false, 3, 1, "object", false)]
    [InlineData(true, 3, 1, "object", false)]
    [InlineData(false, 3, 2, "object", true)]
    [InlineData(true, 3, 2, "object", true)]
    [InlineData(false, 3, 1, "array", false)]
    [InlineData(true, 3, 1, "array", false)]
    [InlineData(false, 3, 2, "array", true)]
    [InlineData(true, 3, 2, "array", true)]
    [InlineData(false, 4, 3, "null", false)]
    [InlineData(true, 4, 3, "null", false)]
    public async Task ReadError_EnforcesConfiguredNestingDepthForHttpResponses(bool asynchronous, int maxNestingDepth, int depth, string leaf, bool expectedException)
    {
        using var request = new TestHttpClientRequestMessage(new Uri(Client.BaseAddress!, $"json-values/errors/{depth}?leaf={leaf}"), Client);
        var response = await request.GetResponseAsync();
        var settings = new ODataMessageReaderSettings();
        settings.MessageQuotas.MaxNestingDepth = maxNestingDepth;
        using var reader = new ODataMessageReader(response, settings);

        if (expectedException)
        {
            ODataException exception = asynchronous ? await Assert.ThrowsAsync<ODataException>(() => reader.ReadErrorAsync()) : Assert.Throws<ODataException>(() => reader.ReadError());
            Assert.Equal(Error.Format(SRResources.ValidationUtils_RecursionDepthLimitReached, maxNestingDepth), exception.Message);
        }
        else
        {
            ODataError error = asynchronous ? await reader.ReadErrorAsync() : reader.ReadError();
            Assert.Equal("complete", Assert.IsType<ODataPrimitiveValue>(error.InnerError!.Properties["after"]).Value);
        }
    }
}

public class JsonValueReadingController : ControllerBase
{
    [HttpGet("json-values/errors/{depth:int:min(0):max(16)}")]
    public IActionResult Get(int depth, string leaf = "null")
    {
        string value = leaf switch
        {
            "null" => "null",
            "object" => "{}",
            "array" => "[]",
            _ => throw new ArgumentException("Unknown leaf value.", nameof(leaf))
        };
        for (int index = 0; index < depth; index++)
        {
            value = index % 2 == 0 ? "{\"value\":" + value + "}" : "[" + value + "]";
        }

        return Content("{\"error\":{\"code\":\"example\",\"message\":\"message\",\"innererror\":{\"payload\":" + value + ",\"after\":\"complete\"}}}", "application/json");
    }
}
