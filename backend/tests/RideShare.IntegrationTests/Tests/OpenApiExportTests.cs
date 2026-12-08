using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using RideShare.API.Services;
using RideShare.IntegrationTests.Factories;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class OpenApiExportTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public OpenApiExportTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void SerializeV3_ProducesValidJsonWithoutCrlfOrCarriageReturns()
    {
        var swaggerProvider = _factory.Services.GetRequiredService<ISwaggerProvider>();
        var document = swaggerProvider.GetSwagger("v1");

        var json = OpenApiExportHelper.SerializeV3(document);

        json.Should().NotContain("\r", "raw carriage returns should not appear in exported OpenAPI JSON");
        json.Should().NotContain("\\r\\n", "JSON-escaped CRLF causes Windows vs Linux contract drift");
        json.Should().EndWith("\n");

        using var parsed = JsonDocument.Parse(json);
        var forgotPasswordSummary = parsed.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/Account/ForgotPassword")
            .GetProperty("post")
            .GetProperty("summary")
            .GetString();

        forgotPasswordSummary.Should().NotBeNullOrWhiteSpace();
        forgotPasswordSummary.Should().NotContain("\r");
        forgotPasswordSummary.Should().Contain("\n");
    }

    [Fact]
    public void NormalizeLineEndings_NormalizesRawAndEscapedCarriageReturns_WhilePreservingLiteralBackslashR()
    {
        var input = "{\r\n  \"summary\": \"Line 1.\\r\\nLine 2.\\rLine 3.\",\r\n  \"literal\": \"C:\\\\raw\\\\new\",\r\n  \"quote\": \"a\\\"b\\r\\nc\"\r\n}\r\n";

        var normalized = OpenApiExportHelper.NormalizeLineEndings(input);

        normalized.Should().Be("{\n  \"summary\": \"Line 1.\\nLine 2.\\nLine 3.\",\n  \"literal\": \"C:\\\\raw\\\\new\",\n  \"quote\": \"a\\\"b\\nc\"\n}\n");

        using var parsed = JsonDocument.Parse(normalized);
        parsed.RootElement.GetProperty("summary").GetString().Should().Be("Line 1.\nLine 2.\nLine 3.");
        parsed.RootElement.GetProperty("literal").GetString().Should().Be("C:\\raw\\new");
        parsed.RootElement.GetProperty("quote").GetString().Should().Be("a\"b\nc");
    }
}