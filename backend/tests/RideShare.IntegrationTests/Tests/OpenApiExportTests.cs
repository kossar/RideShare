using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using FluentValidation;
using FluentValidation.Validators;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.API.Services;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Transport;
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

    [Fact]
    public void OpenApiDocument_HasUniqueOperationIds_ConsistentProblemDetailsErrors_NullableMetadata_AndStringEnums()
    {
        var swaggerProvider = _factory.Services.GetRequiredService<ISwaggerProvider>();
        var document = swaggerProvider.GetSwagger("v1");
        var json = OpenApiExportHelper.SerializeV3(document);

        using var parsed = JsonDocument.Parse(json);
        var root = parsed.RootElement;

        var bearerScheme = root
            .GetProperty("components")
            .GetProperty("securitySchemes")
            .GetProperty("Bearer");
        bearerScheme.GetProperty("type").GetString().Should().Be("http");
        bearerScheme.GetProperty("scheme").GetString().Should().Be("bearer");
        bearerScheme.GetProperty("bearerFormat").GetString().Should().Be("JWT");

        root.TryGetProperty("security", out _).Should().BeFalse(
            "global security must not be set when endpoints include [AllowAnonymous] routes");

        var anonymousOperations = new HashSet<string>(StringComparer.Ordinal)
        {
            "POST /api/v1/Account/Login",
            "POST /api/v1/Account/Register",
            "POST /api/v1/Account/Refresh",
            "POST /api/v1/Account/Logout",
            "POST /api/v1/Account/ForgotPassword",
            "POST /api/v1/Account/ResetPassword",
            "POST /api/v1/Account/ConfirmEmail",
            "GET /api/v1/App/config",
            "GET /api/v1/Faq",
            "GET /api/v1/Locations/geocode",
            "GET /api/v1/Reviews/user/{userId}",
            "GET /api/v1/TransportNeeds",
            "GET /api/v1/TransportNeeds/{id}",
            "GET /api/v1/TransportOffers",
            "GET /api/v1/TransportOffers/{id}",
            "GET /api/v1/Transports/Latest",
            "GET /api/v1/TripShares/{token}",
            "GET /api/v1/Users/{id}/public-profile"
        };

        var operationIds = new HashSet<string>(StringComparer.Ordinal);
        var httpMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "get", "put", "post", "delete", "options", "head", "patch", "trace"
        };
        var allowedErrorSchemas = new[]
        {
            "#/components/schemas/Microsoft.AspNetCore.Mvc.ProblemDetails",
            "#/components/schemas/Microsoft.AspNetCore.Mvc.ValidationProblemDetails"
        };

        foreach (var pathProp in root.GetProperty("paths").EnumerateObject())
        {
            foreach (var methodProp in pathProp.Value.EnumerateObject())
            {
                if (!httpMethods.Contains(methodProp.Name))
                {
                    continue;
                }

                var op = methodProp.Value;
                op.TryGetProperty("operationId", out var opIdProp).Should().BeTrue(
                    $"{methodProp.Name.ToUpperInvariant()} {pathProp.Name} must declare operationId");
                var opId = opIdProp.GetString();
                opId.Should().NotBeNullOrWhiteSpace();
                Regex.IsMatch(opId!, "^[A-Za-z][A-Za-z0-9_]*$").Should().BeTrue(
                    $"operationId '{opId}' must be codegen-friendly");
                operationIds.Add(opId!).Should().BeTrue($"operationId '{opId}' must be unique");

                op.TryGetProperty("tags", out var tagsProp).Should().BeTrue();
                tagsProp.GetArrayLength().Should().BeGreaterThan(0);

                op.TryGetProperty("summary", out var summaryProp).Should().BeTrue();
                summaryProp.GetString().Should().NotBeNullOrWhiteSpace();

                var operationKey = $"{methodProp.Name.ToUpperInvariant()} {pathProp.Name}";
                if (anonymousOperations.Contains(operationKey))
                {
                    op.TryGetProperty("security", out _).Should().BeFalse(
                        $"{operationKey} is anonymous and must not declare Bearer security");
                }
                else
                {
                    op.TryGetProperty("security", out var securityProp).Should().BeTrue(
                        $"{operationKey} requires [Authorize] and must declare Bearer security");
                    securityProp.GetArrayLength().Should().BeGreaterThan(0);
                    securityProp[0].TryGetProperty("Bearer", out _).Should().BeTrue(
                        $"{operationKey} security must reference Bearer");
                }

                foreach (var respProp in op.GetProperty("responses").EnumerateObject())
                {
                    if (!respProp.Name.StartsWith('4') && !respProp.Name.StartsWith('5'))
                    {
                        continue;
                    }

                    respProp.Value.TryGetProperty("content", out var contentProp).Should().BeTrue(
                        $"{methodProp.Name.ToUpperInvariant()} {pathProp.Name} ({respProp.Name}) must declare content");
                    contentProp.TryGetProperty("application/problem+json", out var problemContent).Should().BeTrue(
                        $"{methodProp.Name.ToUpperInvariant()} {pathProp.Name} ({respProp.Name}) must declare application/problem+json");
                    var schemaRef = problemContent.GetProperty("schema").GetProperty("$ref").GetString();
                    allowedErrorSchemas.Should().Contain(
                        schemaRef,
                        $"{methodProp.Name.ToUpperInvariant()} {pathProp.Name} ({respProp.Name}) must use RFC 7807 ProblemDetails");

                    if (respProp.Name == "400")
                    {
                        schemaRef.Should().Be(
                            "#/components/schemas/Microsoft.AspNetCore.Mvc.ValidationProblemDetails",
                            $"{methodProp.Name.ToUpperInvariant()} {pathProp.Name} (400) must declare ValidationProblemDetails");
                    }
                    else
                    {
                        schemaRef.Should().Be(
                            "#/components/schemas/Microsoft.AspNetCore.Mvc.ProblemDetails",
                            $"{methodProp.Name.ToUpperInvariant()} {pathProp.Name} ({respProp.Name}) must declare ProblemDetails");
                    }
                }
            }
        }

        var schemas = root.GetProperty("components").GetProperty("schemas");
        foreach (var schemaProp in schemas.EnumerateObject())
        {
            Regex.IsMatch(schemaProp.Name, "^[a-zA-Z0-9\\.\\-_]+$").Should().BeTrue(
                $"component schema key '{schemaProp.Name}' must match OpenAPI 3.0 key pattern");
        }

        schemas.TryGetProperty("RideShare.Application.DTOs.Common.PagedResult_TransportAdListModel", out _)
            .Should().BeTrue("generic PagedResult<TransportAdListModel> schema must use deterministic OpenAPI-valid key");

        // Non-nullable reference properties (primitive & $ref) must not emit nullable: true
        AssertNullable(schemas, "RideShare.Application.DTOs.Identity.JwtResponse", "token", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Identity.JwtResponse", "refreshToken", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Device.RegisterDeviceRequest", "platform", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Device.RegisterDeviceRequest", "pushToken", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Device.UserDeviceModel", "platform", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Identity.AccountDataExportModel", "profile", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Identity.AccountDataExportModel", "ads", expectedNullable: false);

        // Nullable reference properties (primitive & $ref) must emit nullable: true
        AssertNullable(schemas, "RideShare.Application.DTOs.Device.RegisterDeviceRequest", "deviceName", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Device.UserDeviceModel", "deviceName", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Identity.LogoutRequest", "refreshToken", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Notification.NotificationModel", "linkUrl", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Transport.TransportMatchModel", "vehicle", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Transport.TransportMatchModel", "submitter", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Transport.OfferForNeedRequest", "vehicle", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.TransportNeed.TransportNeedModel", "poster", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.TransportOffer.TransportOfferModel", "poster", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Ad.PosterContactModel", "lastName", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Ad.PosterContactModel", "avatarUrl", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Ad.PosterContactModel", "email", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Identity.UserProfile", "avatarUrl", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Identity.PublicUserProfileModel", "avatarUrl", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Ad.TransportAdListModel", "posterAvatarUrl", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Identity.AvatarResponse", "avatarUrl", expectedNullable: false);

        // Avatar URL fields declare format: "uri" for mobile/OpenAPI clients
        foreach (var (schemaName, propName) in new[]
        {
            ("RideShare.Application.DTOs.Identity.AvatarResponse", "avatarUrl"),
            ("RideShare.Application.DTOs.Identity.UserProfile", "avatarUrl"),
            ("RideShare.Application.DTOs.Identity.PublicUserProfileModel", "avatarUrl"),
            ("RideShare.Application.DTOs.Ad.TransportAdListModel", "posterAvatarUrl"),
            ("RideShare.Application.DTOs.Ad.PosterContactModel", "avatarUrl"),
            ("RideShare.Application.DTOs.Identity.ExportedProfileModel", "avatarUrl"),
            ("RideShare.Application.DTOs.TransportOffer.ConfirmedPassengerModel", "avatarUrl")
        })
        {
            schemas.GetProperty(schemaName)
                .GetProperty("properties")
                .GetProperty(propName)
                .GetProperty("format")
                .GetString()
                .Should().Be("uri", $"{schemaName}.{propName} should declare OpenAPI format 'uri'");
        }
        AssertNullable(schemas, "RideShare.Application.DTOs.Location.CreateUpdateLocationModel", "address", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Location.LocationModel", "address", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Location.MaskedLocationModel", "address", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Vehicle.CreateUpdateVehicleModel", "number", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Vehicle.UpdateVehicleRequest", "number", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Vehicle.VehicleModel", "number", expectedNullable: false);
        AssertNullable(schemas, "RideShare.Application.DTOs.Vehicle.MaskedVehicleModel", "number", expectedNullable: true);

        // Write schemas mark address/number required; PII-masked read schemas omit them from required
        AssertRequiredContains(schemas, "RideShare.Application.DTOs.Location.CreateUpdateLocationModel", "address", "city", "country");
        AssertRequiredContains(schemas, "RideShare.Application.DTOs.Location.LocationModel", "id", "address", "city", "country");
        AssertRequiredExcludes(schemas, "RideShare.Application.DTOs.Location.MaskedLocationModel", "address");
        AssertRequiredContains(schemas, "RideShare.Application.DTOs.Vehicle.CreateUpdateVehicleModel", "number");
        AssertRequiredContains(schemas, "RideShare.Application.DTOs.Vehicle.UpdateVehicleRequest", "number");
        AssertRequiredContains(schemas, "RideShare.Application.DTOs.Vehicle.VehicleModel", "id", "userId", "number");
        AssertRequiredExcludes(schemas, "RideShare.Application.DTOs.Vehicle.MaskedVehicleModel", "number");

        // Enum serialization: string enums only (no integer enums)
        foreach (var schemaProp in schemas.EnumerateObject())
        {
            if (schemaProp.Value.TryGetProperty("enum", out _))
            {
                schemaProp.Value.GetProperty("type").GetString().Should().Be("string");
            }

            if (schemaProp.Value.TryGetProperty("properties", out var props))
            {
                foreach (var prop in props.EnumerateObject())
                {
                    if (prop.Value.TryGetProperty("enum", out _))
                    {
                        prop.Value.GetProperty("type").GetString().Should().Be(
                            "string",
                            $"{schemaProp.Name}.{prop.Name} must serialize enum values as strings");
                    }
                }
            }
        }

        AssertStringEnum(schemas, "RideShare.Application.DTOs.Device.RegisterDeviceRequest", "platform", ["iOS", "Android", "Web"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.Device.UserDeviceModel", "platform", ["iOS", "Android", "Web"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.Alert.CreateSavedAlertRequest", "adType", ["Any", "Need", "Offer"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.Transport.TransportMatchModel", "status", ["Submitted", "Accepted", "Denied", "Completed", "Cancelled", "NoShow", "Expired"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.Transport.ScheduleItemModel", "status", ["Open", "Submitted", "Accepted", "Denied", "Completed", "Cancelled", "NoShow", "Expired"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.Moderation.CreateReportRequest", "category", ["Harassment", "UnsafeBehavior", "SpamScam", "NoShow", "Other"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.Moderation.ReportModel", "category", ["Harassment", "UnsafeBehavior", "SpamScam", "NoShow", "Other"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.Moderation.ReportModel", "status", ["Open", "Resolved", "Dismissed"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.Moderation.ResolveReportRequest", "status", ["Resolved", "Dismissed"]);
        AssertStringEnum(schemas, "RideShare.Application.DTOs.TransportNeed.CreateUpdateTransportNeedModel", "luggageSize", ["None", "Small", "Medium", "Large"]);
        AssertStringEnumArray(schemas, "RideShare.Application.DTOs.TransportOffer.CreateUpdateTransportOfferModel", "acceptedPaymentMethods", ["Cash", "BankTransfer"]);
        AssertStringEnumArray(schemas, "RideShare.Application.DTOs.TransportOffer.UpdateTransportOfferRequest", "acceptedPaymentMethods", ["Cash", "BankTransfer"]);
        AssertStringEnumArray(schemas, "RideShare.Application.DTOs.TransportOffer.TransportOfferModel", "acceptedPaymentMethods", ["Cash", "BankTransfer"]);
        AssertStringEnumArray(schemas, "RideShare.Application.DTOs.Ad.TransportAdListModel", "acceptedPaymentMethods", ["Cash", "BankTransfer"]);
        AssertStringEnumArray(schemas, "RideShare.Application.DTOs.Transport.TransportMatchModel", "acceptedPaymentMethods", ["Cash", "BankTransfer"]);
        AssertStringEnumArray(schemas, "RideShare.Application.DTOs.Transport.ScheduleItemModel", "acceptedPaymentMethods", ["Cash", "BankTransfer"]);
        AssertNullable(schemas, "RideShare.Application.DTOs.TransportOffer.TransportOfferModel", "paymentInstructions", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Transport.TransportMatchModel", "paymentInstructions", expectedNullable: true);
        AssertNullable(schemas, "RideShare.Application.DTOs.Transport.ScheduleItemModel", "paymentInstructions", expectedNullable: true);

        // Explicit chat read-receipt endpoint exists
        var paths = root.GetProperty("paths");

        // Account_UploadAvatar requires multipart 'file' and declares 413/415 ProblemDetails responses
        var uploadAvatarOp = paths.GetProperty("/api/v1/Account/Avatar").GetProperty("post");
        var uploadAvatarSchema = uploadAvatarOp
            .GetProperty("requestBody")
            .GetProperty("content")
            .GetProperty("multipart/form-data")
            .GetProperty("schema");
        uploadAvatarSchema.GetProperty("required")
            .EnumerateArray()
            .Select(e => e.GetString())
            .Should().Contain("file");
        var uploadAvatarResponses = uploadAvatarOp.GetProperty("responses");
        uploadAvatarResponses.TryGetProperty("413", out _).Should().BeTrue();
        uploadAvatarResponses.TryGetProperty("415", out _).Should().BeTrue();
        var expectedAdFilterQueryParams = new[]
        {
            "page",
            "pageSize",
            "originCity",
            "destinationCity",
            "fromDate",
            "toDate",
            "maxPrice",
            "minSeats",
            "sortBy",
            "originLat",
            "originLng",
            "destLat",
            "destLng",
            "maxDetourKm",
            "luggageSize",
            "paymentMethod",
            "petsAllowed",
            "smokingAllowed",
            "flexiblePickup",
            "instantBookOnly",
            "includeFull",
            "minRating",
            "verifiedEmailOnly",
            "verifiedOnly",
            "departureWindows",
            "utcOffsetMinutes"
        };

        foreach (var listingPath in new[] { "/api/v1/TransportNeeds", "/api/v1/TransportOffers" })
        {
            var queryParamNames = paths.GetProperty(listingPath).GetProperty("get").GetProperty("parameters")
                .EnumerateArray()
                .Where(p => p.GetProperty("in").GetString() == "query")
                .Select(p => p.GetProperty("name").GetString()!)
                .ToArray();

            queryParamNames.Should().BeEquivalentTo(expectedAdFilterQueryParams,
                $"{listingPath} must expose all paging and AdFilterParams query parameters in camelCase");
        }

        var offerListParams = paths.GetProperty("/api/v1/TransportOffers").GetProperty("get").GetProperty("parameters");
        var paymentMethodParam = offerListParams.EnumerateArray().Should().ContainSingle(p =>
            p.GetProperty("name").GetString() == "paymentMethod" && p.GetProperty("in").GetString() == "query").Subject;
        paymentMethodParam.GetProperty("schema").GetProperty("type").GetString().Should().Be("string");
        paymentMethodParam.GetProperty("schema").GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToArray()
            .Should().BeEquivalentTo(["Cash", "BankTransfer"]);
        paths.TryGetProperty("/api/v1/Transports/{id}/messages/read", out var readPath).Should().BeTrue();
        readPath.TryGetProperty("post", out var readOp).Should().BeTrue();
        readOp.GetProperty("operationId").GetString().Should().Be("Transports_MarkMessagesAsRead");

        // Single-match GET endpoint exists with participant 403/404 responses
        paths.TryGetProperty("/api/v1/Transports/{id}", out var getMatchPath).Should().BeTrue();
        getMatchPath.TryGetProperty("get", out var getMatchOp).Should().BeTrue();
        getMatchOp.GetProperty("operationId").GetString().Should().Be("Transports_GetById");
        var getMatchResponses = getMatchOp.GetProperty("responses");
        getMatchResponses.TryGetProperty("200", out _).Should().BeTrue();
        getMatchResponses.TryGetProperty("401", out _).Should().BeTrue();
        getMatchResponses.TryGetProperty("403", out _).Should().BeTrue();
        getMatchResponses.TryGetProperty("404", out _).Should().BeTrue();

        // Anonymous mobile bootstrap config endpoint exists with strongly typed AppClientConfigModel schema
        paths.TryGetProperty("/api/v1/App/config", out var appConfigPath).Should().BeTrue();
        appConfigPath.TryGetProperty("get", out var appConfigOp).Should().BeTrue();
        appConfigOp.GetProperty("operationId").GetString().Should().Be("App_GetConfig");
        appConfigOp.TryGetProperty("security", out _).Should().BeFalse();
        const string appConfigSchemaName = "RideShare.Application.DTOs.App.AppClientConfigModel";
        schemas.TryGetProperty(appConfigSchemaName, out _).Should().BeTrue();
        AssertRequiredContains(
            schemas,
            appConfigSchemaName,
            "iosMinVersion",
            "iosLatestVersion",
            "iosStoreUrl",
            "androidMinVersion",
            "androidLatestVersion",
            "androidStoreUrl",
            "maintenanceMode",
            "maintenanceMessage",
            "supportEmail",
            "privacyPolicyUrl",
            "termsOfServiceUrl");

        // Paginated match & admin list endpoints document page/pageSize and PagedResult schemas
        foreach (var (pagedPath, pagedSchemaName, hasStatusEnum) in new[]
        {
            ("/api/v1/Transports/for-need/{needId}", "RideShare.Application.DTOs.Common.PagedResult_TransportMatchModel", true),
            ("/api/v1/Transports/for-offer/{offerId}", "RideShare.Application.DTOs.Common.PagedResult_TransportMatchModel", true),
            ("/api/v1/Admin/reports", "RideShare.Application.DTOs.Common.PagedResult_ReportModel", true),
            ("/api/v1/Admin/users", "RideShare.Application.DTOs.Common.PagedResult_AdminUserModel", false)
        })
        {
            var getOp = paths.GetProperty(pagedPath).GetProperty("get");
            var paramNames = getOp.GetProperty("parameters").EnumerateArray()
                .Select(p => p.GetProperty("name").GetString())
                .ToArray();
            paramNames.Should().Contain(["page", "pageSize"]);
            if (hasStatusEnum)
            {
                paramNames.Should().Contain("status");
                getOp.GetProperty("responses").TryGetProperty("400", out _).Should().BeTrue($"{pagedPath} should document 400 ValidationProblemDetails");
            }

            var okSchema = getOp.GetProperty("responses").GetProperty("200")
                .GetProperty("content").GetProperty("application/json").GetProperty("schema");
            var okSchemaRef = okSchema.TryGetProperty("$ref", out var r)
                ? r.GetString()
                : okSchema.GetProperty("allOf")[0].GetProperty("$ref").GetString();
            okSchemaRef.Should().Be($"#/components/schemas/{pagedSchemaName}");
        }

        // Idempotent endpoints expose optional Idempotency-Key header parameter and 409 ProblemDetails response
        var idempotentOperations = new (string Path, string Method)[]
        {
            ("/api/v1/Transports/offer-for-need/{needId}", "post"),
            ("/api/v1/Transports/request-for-offer/{offerId}", "post"),
            ("/api/v1/Transports/{id}/messages", "post"),
            ("/api/v1/Transports/{id}/accept", "post"),
            ("/api/v1/Transports/{id}/decline", "post"),
            ("/api/v1/Transports/{id}/cancel", "post"),
            ("/api/v1/Transports/{id}/complete", "post"),
            ("/api/v1/Transports/{id}/no-show", "post"),
            ("/api/v1/TransportNeeds", "post"),
            ("/api/v1/TransportOffers", "post"),
            ("/api/v1/Locations", "post"),
            ("/api/v1/Vehicles", "post"),
            ("/api/v1/Alerts", "post"),
            ("/api/v1/Reports", "post"),
            ("/api/v1/Reviews", "post"),
            ("/api/v1/Account/Blocks", "post")
        };

        foreach (var (path, method) in idempotentOperations)
        {
            var op = paths.GetProperty(path).GetProperty(method);
            op.TryGetProperty("parameters", out var parameters).Should().BeTrue($"{method.ToUpperInvariant()} {path} should declare parameters");
            var hasOptionalIdempotencyHeader = parameters.EnumerateArray().Any(p =>
                p.GetProperty("name").GetString() == "Idempotency-Key"
                && p.GetProperty("in").GetString() == "header"
                && (!p.TryGetProperty("required", out var req) || !req.GetBoolean())
                && p.GetProperty("schema").GetProperty("type").GetString() == "string"
                && p.GetProperty("schema").GetProperty("maxLength").GetInt32() == 128);
            hasOptionalIdempotencyHeader.Should().BeTrue($"{method.ToUpperInvariant()} {path} should declare optional Idempotency-Key header");
            op.GetProperty("responses").TryGetProperty("409", out _).Should().BeTrue($"{method.ToUpperInvariant()} {path} should document 409 Conflict");
        }

        // Refresh endpoint validates Idempotency-Key for grace-window retries without IdempotencyFilter 409 semantics
        var refreshOp = paths.GetProperty("/api/v1/Account/Refresh").GetProperty("post");
        refreshOp.GetProperty("operationId").GetString().Should().Be("Account_Refresh");
        refreshOp.TryGetProperty("parameters", out var refreshParams).Should().BeTrue("POST /api/v1/Account/Refresh should declare parameters");
        var refreshIdempotencyHeader = refreshParams.EnumerateArray().Should().ContainSingle(p =>
            p.GetProperty("name").GetString() == "Idempotency-Key"
            && p.GetProperty("in").GetString() == "header").Subject;
        (!refreshIdempotencyHeader.TryGetProperty("required", out var refreshReq) || !refreshReq.GetBoolean())
            .Should().BeTrue("Idempotency-Key on POST /api/v1/Account/Refresh must be optional");
        refreshIdempotencyHeader.GetProperty("schema").GetProperty("type").GetString().Should().Be("string");
        refreshIdempotencyHeader.GetProperty("schema").GetProperty("maxLength").GetInt32().Should().Be(128);
        refreshOp.GetProperty("responses").TryGetProperty("409", out _).Should().BeFalse("POST /api/v1/Account/Refresh does not return 409 Conflict");

        // Every RideShare.Application schema with non-nullable properties must emit OpenAPI required arrays
        foreach (var schemaProp in schemas.EnumerateObject())
        {
            if (!schemaProp.Name.StartsWith("RideShare.Application.", StringComparison.Ordinal))
            {
                continue;
            }

            if (!schemaProp.Value.TryGetProperty("properties", out var props))
            {
                continue;
            }

            var expectedRequired = props.EnumerateObject()
                .Where(p => !p.Value.TryGetProperty("nullable", out var n) || !n.GetBoolean())
                .Select(p => p.Name)
                .ToArray();

            if (expectedRequired.Length == 0)
            {
                continue;
            }

            schemaProp.Value.TryGetProperty("required", out var reqProp).Should().BeTrue(
                $"{schemaProp.Name} has non-nullable properties and must emit a required array");
            var actualRequired = reqProp.EnumerateArray().Select(e => e.GetString()).ToArray();
            actualRequired.Should().BeEquivalentTo(
                expectedRequired,
                $"{schemaProp.Name} required array must match all non-nullable properties");
        }

        // PUT endpoints use dedicated Update*Request schemas excluding server-owned read-only fields
        var putSchemaExpectations = new (string Path, string SchemaName)[]
        {
            ("/api/v1/Locations/{id}", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel"),
            ("/api/v1/TransportNeeds/{id}", "RideShare.Application.DTOs.TransportNeed.UpdateTransportNeedRequest"),
            ("/api/v1/TransportOffers/{id}", "RideShare.Application.DTOs.TransportOffer.UpdateTransportOfferRequest"),
            ("/api/v1/Vehicles/{id}", "RideShare.Application.DTOs.Vehicle.UpdateVehicleRequest")
        };

        var forbiddenPutFields = new[]
        {
            "userId", "scheduleId", "createdAt", "isOwner", "remainingSeatCount", "poster"
        };

        foreach (var (path, schemaName) in putSchemaExpectations)
        {
            var putBodySchema = paths.GetProperty(path)
                .GetProperty("put")
                .GetProperty("requestBody")
                .GetProperty("content")
                .GetProperty("application/json")
                .GetProperty("schema");

            var putBodySchemaRef = putBodySchema.TryGetProperty("$ref", out var directRef)
                ? directRef.GetString()
                : putBodySchema.GetProperty("allOf")[0].GetProperty("$ref").GetString();

            putBodySchemaRef.Should().Be($"#/components/schemas/{schemaName}");

            var props = schemas.GetProperty(schemaName).GetProperty("properties");
            foreach (var forbidden in forbiddenPutFields)
            {
                props.TryGetProperty(forbidden, out _).Should().BeFalse(
                    $"{schemaName} must exclude server-owned read-only field '{forbidden}'");
            }
        }

        // Write endpoints use non-nullable Location/Vehicle request schemas; read endpoints use PII-masked models
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportNeed.CreateUpdateTransportNeedModel", "startLocation", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportNeed.CreateUpdateTransportNeedModel", "destinationLocation", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportNeed.UpdateTransportNeedRequest", "startLocation", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportNeed.UpdateTransportNeedRequest", "destinationLocation", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.CreateUpdateTransportOfferModel", "startLocation", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.CreateUpdateTransportOfferModel", "destinationLocation", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.CreateUpdateTransportOfferModel", "vehicle", "RideShare.Application.DTOs.Vehicle.CreateUpdateVehicleModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.UpdateTransportOfferRequest", "startLocation", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.UpdateTransportOfferRequest", "destinationLocation", "RideShare.Application.DTOs.Location.CreateUpdateLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.UpdateTransportOfferRequest", "vehicle", "RideShare.Application.DTOs.Vehicle.CreateUpdateVehicleModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.Transport.OfferForNeedRequest", "vehicle", "RideShare.Application.DTOs.Vehicle.CreateUpdateVehicleModel");

        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportNeed.TransportNeedModel", "startLocation", "RideShare.Application.DTOs.Location.MaskedLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportNeed.TransportNeedModel", "destinationLocation", "RideShare.Application.DTOs.Location.MaskedLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.TransportOfferModel", "startLocation", "RideShare.Application.DTOs.Location.MaskedLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.TransportOfferModel", "destinationLocation", "RideShare.Application.DTOs.Location.MaskedLocationModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.TransportOffer.TransportOfferModel", "vehicle", "RideShare.Application.DTOs.Vehicle.MaskedVehicleModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.Transport.TransportMatchModel", "vehicle", "RideShare.Application.DTOs.Vehicle.MaskedVehicleModel");
        AssertSchemaPropertyRef(schemas, "RideShare.Application.DTOs.Transport.ScheduleItemModel", "vehicle", "RideShare.Application.DTOs.Vehicle.MaskedVehicleModel");

        // Ad GET models exclude write-only request fields
        foreach (var writeOnlyField in new[] { "saveStartLocationToProfile", "saveDestinationLocationToProfile", "recurrenceDates", "scheduleName" })
        {
            schemas.GetProperty("RideShare.Application.DTOs.TransportNeed.TransportNeedModel")
                .GetProperty("properties").TryGetProperty(writeOnlyField, out _).Should().BeFalse();
            schemas.GetProperty("RideShare.Application.DTOs.TransportOffer.TransportOfferModel")
                .GetProperty("properties").TryGetProperty(writeOnlyField, out _).Should().BeFalse();
        }
        schemas.GetProperty("RideShare.Application.DTOs.TransportOffer.TransportOfferModel")
            .GetProperty("properties").TryGetProperty("saveVehicleToProfile", out _).Should().BeFalse();

        // /mine endpoints declare status enum and 400 ValidationProblemDetails
        foreach (var minePath in new[] { "/api/v1/TransportNeeds/mine", "/api/v1/TransportOffers/mine" })
        {
            var mineOp = paths.GetProperty(minePath).GetProperty("get");
            mineOp.GetProperty("responses").TryGetProperty("400", out _).Should().BeTrue($"{minePath} should document 400 ValidationProblemDetails");
            var statusParam = mineOp.GetProperty("parameters").EnumerateArray()
                .Single(p => p.GetProperty("name").GetString() == "status");
            var statusEnum = statusParam.GetProperty("schema").GetProperty("enum")
                .EnumerateArray().Select(e => e.GetString()).ToArray();
            statusEnum.Should().BeEquivalentTo(["active", "past", "all"]);
        }

        // MatchStatusChangedEvent SignalR payload schema is exposed in components.schemas
        const string matchEventSchemaName = "RideShare.Application.DTOs.Transport.MatchStatusChangedEvent";
        schemas.TryGetProperty(matchEventSchemaName, out var matchEventSchema).Should().BeTrue();
        matchEventSchema.GetProperty("required").EnumerateArray().Select(e => e.GetString())
            .Should().BeEquivalentTo(["transportId", "transportNeedId", "transportOfferId", "status", "occurredAtUtc"]);
        AssertStringEnum(schemas, matchEventSchemaName, "status", ["Submitted", "Accepted", "Denied", "Completed", "Cancelled", "NoShow", "Expired"]);

        // Name casing is aligned across Register, JwtResponse, UserProfile, and PosterContactModel
        foreach (var identitySchema in new[]
        {
            "RideShare.Application.DTOs.Identity.Register",
            "RideShare.Application.DTOs.Identity.JwtResponse",
            "RideShare.Application.DTOs.Identity.UserProfile",
            "RideShare.Application.DTOs.Ad.PosterContactModel"
        })
        {
            var props = schemas.GetProperty(identitySchema).GetProperty("properties");
            props.TryGetProperty("firstName", out _).Should().BeTrue($"{identitySchema} must use firstName");
            props.TryGetProperty("lastName", out _).Should().BeTrue($"{identitySchema} must use lastName");
            props.TryGetProperty("firstname", out _).Should().BeFalse($"{identitySchema} must not use lowercase firstname");
            props.TryGetProperty("lastname", out _).Should().BeFalse($"{identitySchema} must not use lowercase lastname");
        }

        // Traveler profile enums and fields are exposed on UpdateProfileRequest, UserProfile, PublicUserProfileModel, and PosterContactModel
        foreach (var travelerSchema in new[]
        {
            "RideShare.Application.DTOs.Identity.UpdateProfileRequest",
            "RideShare.Application.DTOs.Identity.UserProfile",
            "RideShare.Application.DTOs.Identity.PublicUserProfileModel",
            "RideShare.Application.DTOs.Ad.PosterContactModel"
        })
        {
            var props = schemas.GetProperty(travelerSchema).GetProperty("properties");
            props.TryGetProperty("bio", out _).Should().BeTrue($"{travelerSchema} must expose bio");
            props.TryGetProperty("spokenLanguages", out _).Should().BeTrue($"{travelerSchema} must expose spokenLanguages");
            AssertStringEnum(schemas, travelerSchema, "chattiness", ["Quiet", "Moderate", "Chatty"]);
            AssertStringEnum(schemas, travelerSchema, "musicPreference", ["NoMusic", "DriversChoice", "OpenToRequests"]);
        }
    }

    [Fact]
    public void OpenApiDocument_DocumentsProblemDetailsExtensions_AndAllApiErrorCodes()
    {
        var swaggerProvider = _factory.Services.GetRequiredService<ISwaggerProvider>();
        var document = swaggerProvider.GetSwagger("v1");
        var json = OpenApiExportHelper.SerializeV3(document);

        using var parsed = JsonDocument.Parse(json);
        var schemas = parsed.RootElement.GetProperty("components").GetProperty("schemas");

        const string apiErrorCodesSchemaName = "RideShare.Application.DTOs.Common.ApiErrorCodes";
        schemas.TryGetProperty(apiErrorCodesSchemaName, out var apiErrorCodesSchema).Should().BeTrue(
            "ApiErrorCodes enum schema must be registered in components.schemas");
        apiErrorCodesSchema.GetProperty("type").GetString().Should().Be("string");

        var expectedErrorCodes = typeof(ApiErrorCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToArray();
        expectedErrorCodes.Should().NotBeEmpty();

        var actualErrorCodes = apiErrorCodesSchema.GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString())
            .ToArray();
        actualErrorCodes.Should().BeEquivalentTo(expectedErrorCodes);
        actualErrorCodes.Should().Contain([
            ApiErrorCodes.EmailVerificationRequired,
            ApiErrorCodes.NoShowCooldown,
            ApiErrorCodes.ScheduleConflict,
            ApiErrorCodes.InvalidCredentials,
            ApiErrorCodes.InvalidRefreshToken,
            ApiErrorCodes.AccountLocked,
            ApiErrorCodes.RateLimitExceeded,
            ApiErrorCodes.IdempotencyKeyInProgress
        ]);

        foreach (var problemSchemaName in new[]
        {
            "Microsoft.AspNetCore.Mvc.ProblemDetails",
            "Microsoft.AspNetCore.Mvc.ValidationProblemDetails"
        })
        {
            schemas.TryGetProperty(problemSchemaName, out var problemSchema).Should().BeTrue();
            var props = problemSchema.GetProperty("properties");

            // Standard RFC 7807 fields remain intact
            props.TryGetProperty("type", out _).Should().BeTrue();
            props.TryGetProperty("title", out _).Should().BeTrue();
            props.TryGetProperty("status", out _).Should().BeTrue();
            props.TryGetProperty("detail", out _).Should().BeTrue();
            props.TryGetProperty("instance", out _).Should().BeTrue();

            // Runtime extensions documented as nullable & optional
            AssertSchemaPropertyRef(schemas, problemSchemaName, "code", apiErrorCodesSchemaName);
            AssertNullable(schemas, problemSchemaName, "code", expectedNullable: true);

            props.GetProperty("traceId").GetProperty("type").GetString().Should().Be("string");
            AssertNullable(schemas, problemSchemaName, "traceId", expectedNullable: true);

            props.GetProperty("correlationId").GetProperty("type").GetString().Should().Be("string");
            AssertNullable(schemas, problemSchemaName, "correlationId", expectedNullable: true);

            AssertRequiredExcludes(schemas, problemSchemaName, "code", "traceId", "correlationId");
        }

        schemas.GetProperty("Microsoft.AspNetCore.Mvc.ValidationProblemDetails")
            .GetProperty("properties")
            .TryGetProperty("errors", out _)
            .Should().BeTrue();
    }

    [Fact]
    public async Task ErrorResponses_AtRuntime_ReturnRfc7807ProblemDetails()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        // 401 from [Authorize] challenge
        var unauthResp = await client.GetAsync("api/v1/Devices");
        unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        unauthResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var unauthProblem = await unauthResp.Content.ReadFromJsonAsync<ProblemDetails>();
        unauthProblem.Should().NotBeNull();
        unauthProblem!.Status.Should().Be(401);
        unauthProblem.Title.Should().NotBeNullOrWhiteSpace();

        // 401 from Account/Login
        var badLoginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new
        {
            email = "nonexistent@rideshare.ee",
            password = "WrongPassword1!"
        });
        badLoginResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        badLoginResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var badLoginProblem = await badLoginResp.Content.ReadFromJsonAsync<ProblemDetails>();
        badLoginProblem.Should().NotBeNull();
        badLoginProblem!.Status.Should().Be(401);
        badLoginProblem.Title.Should().Be("Invalid email or password.");
    }

    [Fact]
    public void OpenApiDocument_RequiredQueryParameters_MatchFluentValidationRules()
    {
        var swaggerProvider = _factory.Services.GetRequiredService<ISwaggerProvider>();
        var document = swaggerProvider.GetSwagger("v1");
        var json = OpenApiExportHelper.SerializeV3(document);

        using var parsed = JsonDocument.Parse(json);
        var paths = parsed.RootElement.GetProperty("paths");

        // Explicit assertions for Transports_GetSuggestions and Devices_UnregisterDeviceByToken
        AssertQueryParamRequired(paths, "/api/v1/Transports/suggestions", "get", "adType", expectedRequired: true);
        AssertQueryParamRequired(paths, "/api/v1/Transports/suggestions", "get", "adId", expectedRequired: true);
        AssertQueryParamRequired(paths, "/api/v1/Transports/suggestions", "get", "page", expectedRequired: false);
        AssertQueryParamRequired(paths, "/api/v1/Transports/suggestions", "get", "pageSize", expectedRequired: false);
        AssertQueryParamRequired(paths, "/api/v1/Devices", "delete", "pushToken", expectedRequired: true);

        // Generalized guard: every [FromQuery] DTO property rejected when empty by FluentValidation
        // (via NotEmpty or default-instance validation) must be emitted as required: true in OpenAPI.
        var apiExplorer = _factory.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>();
        using var scope = _factory.Services.CreateScope();
        var checkedValidatedQueryTypes = new HashSet<Type>();

        foreach (var apiDesc in apiExplorer.ApiDescriptionGroups.Items.SelectMany(g => g.Items))
        {
            if (string.IsNullOrWhiteSpace(apiDesc.RelativePath) || string.IsNullOrWhiteSpace(apiDesc.HttpMethod))
            {
                continue;
            }

            foreach (var actionParam in apiDesc.ActionDescriptor.Parameters)
            {
                if (actionParam.BindingInfo?.BindingSource != BindingSource.Query)
                {
                    continue;
                }

                var dtoType = actionParam.ParameterType;
                if (!dtoType.IsClass || dtoType == typeof(string))
                {
                    continue;
                }

                var validatorType = typeof(IValidator<>).MakeGenericType(dtoType);
                if (scope.ServiceProvider.GetService(validatorType) is not IValidator validator)
                {
                    continue;
                }

                checkedValidatedQueryTypes.Add(dtoType);

                var clrToQueryName = dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .ToDictionary(
                        p => p.Name,
                        p => p.GetCustomAttribute<QueryParamNameAttribute>()?.Name ?? p.Name,
                        StringComparer.OrdinalIgnoreCase);

                var requiredParamNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // 1. Properties with FluentValidation INotEmptyValidator rules
                var descriptor = validator.CreateDescriptor();
                foreach (var member in descriptor.GetMembersWithValidators())
                {
                    if (member.Any(v => v.Validator is INotEmptyValidator))
                    {
                        var queryName = clrToQueryName.TryGetValue(member.Key, out var mapped)
                            ? mapped
                            : member.Key;
                        requiredParamNames.Add(queryName);
                    }
                }

                // 2. Properties that fail validation on an empty/default DTO instance
                var defaultInstance = Activator.CreateInstance(dtoType)!;
                var validationResult = validator.Validate(new ValidationContext<object>(defaultInstance));
                foreach (var error in validationResult.Errors)
                {
                    var queryName = clrToQueryName.TryGetValue(error.PropertyName, out var mapped)
                        ? mapped
                        : error.PropertyName;
                    requiredParamNames.Add(queryName);
                }

                if (requiredParamNames.Count == 0)
                {
                    continue;
                }

                var openApiPath = "/" + apiDesc.RelativePath.TrimStart('/');
                var httpMethod = apiDesc.HttpMethod.ToLowerInvariant();
                foreach (var requiredParamName in requiredParamNames)
                {
                    AssertQueryParamRequired(paths, openApiPath, httpMethod, requiredParamName, expectedRequired: true);
                }
            }
        }

        checkedValidatedQueryTypes.Should().Contain(typeof(TransportSuggestionsQuery));
        checkedValidatedQueryTypes.Should().Contain(typeof(UnregisterDeviceByTokenQuery));
    }

    [Fact]
    public void OpenApiDocument_MandatoryRequestBodies_EmitRequiredTrue_WhileEmptyBodyAllowedEndpointsOmitIt()
    {
        var swaggerProvider = _factory.Services.GetRequiredService<ISwaggerProvider>();
        var document = swaggerProvider.GetSwagger("v1");
        var json = OpenApiExportHelper.SerializeV3(document);

        using var parsed = JsonDocument.Parse(json);
        var paths = parsed.RootElement.GetProperty("paths");

        var optionalBodyOperations = new HashSet<string>(StringComparer.Ordinal)
        {
            "POST /api/v1/Account/Logout",
            "POST /api/v1/Transports/{id}/cancel",
            "POST /api/v1/Transports/{id}/no-show",
            "POST /api/v1/TransportOffers/{id}/waitlist",
            "DELETE /api/v1/TransportOffers/{id}",
            "DELETE /api/v1/TransportOffers/schedule/{scheduleId}",
            "DELETE /api/v1/TransportNeeds/{id}",
            "DELETE /api/v1/TransportNeeds/schedule/{scheduleId}"
        };

        var expectedMandatoryBodyOperations = new[]
        {
            "POST /api/v1/Account/Login",
            "POST /api/v1/Account/Register",
            "POST /api/v1/Account/Refresh",
            "PUT /api/v1/Account/Profile",
            "POST /api/v1/Account/ChangePassword",
            "POST /api/v1/Account/Avatar",
            "POST /api/v1/TransportOffers",
            "POST /api/v1/TransportNeeds",
            "POST /api/v1/Transports/offer-for-need/{needId}",
            "POST /api/v1/Transports/request-for-offer/{offerId}",
            "POST /api/v1/Reviews",
            "POST /api/v1/Reports",
            "POST /api/v1/Transports/{id}/messages"
        };

        var httpMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "get", "put", "post", "delete", "options", "head", "patch", "trace"
        };

        var observedOptional = new HashSet<string>(StringComparer.Ordinal);
        var observedMandatory = new HashSet<string>(StringComparer.Ordinal);

        foreach (var pathProp in paths.EnumerateObject())
        {
            foreach (var methodProp in pathProp.Value.EnumerateObject())
            {
                if (!httpMethods.Contains(methodProp.Name))
                {
                    continue;
                }

                if (!methodProp.Value.TryGetProperty("requestBody", out var requestBody))
                {
                    continue;
                }

                var operationKey = $"{methodProp.Name.ToUpperInvariant()} {pathProp.Name}";
                var isRequired = requestBody.TryGetProperty("required", out var reqProp) && reqProp.GetBoolean();

                if (optionalBodyOperations.Contains(operationKey))
                {
                    isRequired.Should().BeFalse(
                        $"{operationKey} allows empty bodies and must keep requestBody.required false/omitted");
                    observedOptional.Add(operationKey);
                }
                else
                {
                    isRequired.Should().BeTrue(
                        $"{operationKey} has a mandatory request body and must emit requestBody.required: true");
                    observedMandatory.Add(operationKey);
                }
            }
        }

        observedOptional.Should().BeEquivalentTo(optionalBodyOperations);
        observedMandatory.Should().Contain(expectedMandatoryBodyOperations);
    }

    private static void AssertQueryParamRequired(
        JsonElement paths,
        string path,
        string method,
        string paramName,
        bool expectedRequired)
    {
        var op = paths.GetProperty(path).GetProperty(method);
        var param = op.GetProperty("parameters").EnumerateArray()
            .Should().ContainSingle(
                p => p.GetProperty("in").GetString() == "query"
                    && string.Equals(p.GetProperty("name").GetString(), paramName, StringComparison.OrdinalIgnoreCase),
                $"{method.ToUpperInvariant()} {path} should declare query parameter '{paramName}'")
            .Subject;

        var isRequired = param.TryGetProperty("required", out var reqProp) && reqProp.GetBoolean();
        isRequired.Should().Be(
            expectedRequired,
            $"{method.ToUpperInvariant()} {path} query parameter '{paramName}' required flag should be {expectedRequired}");
    }

    private static void AssertNullable(JsonElement schemas, string schemaName, string propertyName, bool expectedNullable)
    {
        var prop = schemas.GetProperty(schemaName).GetProperty("properties").GetProperty(propertyName);
        var isNullable = prop.TryGetProperty("nullable", out var nullableProp) && nullableProp.GetBoolean();
        isNullable.Should().Be(
            expectedNullable,
            $"{schemaName}.{propertyName} nullable flag should be {expectedNullable}");
    }

    private static void AssertRequiredContains(JsonElement schemas, string schemaName, params string[] expectedFields)
    {
        var required = schemas.GetProperty(schemaName).GetProperty("required")
            .EnumerateArray().Select(e => e.GetString()).ToArray();
        required.Should().Contain(expectedFields, $"{schemaName} must require {string.Join(", ", expectedFields)}");
    }

    private static void AssertRequiredExcludes(JsonElement schemas, string schemaName, params string[] excludedFields)
    {
        var schema = schemas.GetProperty(schemaName);
        if (!schema.TryGetProperty("required", out var reqProp))
        {
            return;
        }

        var required = reqProp.EnumerateArray().Select(e => e.GetString()).ToArray();
        required.Should().NotContain(excludedFields, $"{schemaName} must not require {string.Join(", ", excludedFields)}");
    }

    private static void AssertSchemaPropertyRef(JsonElement schemas, string schemaName, string propertyName, string expectedTargetSchema)
    {
        var prop = schemas.GetProperty(schemaName).GetProperty("properties").GetProperty(propertyName);
        var refValue = prop.TryGetProperty("$ref", out var directRef)
            ? directRef.GetString()
            : prop.GetProperty("allOf")[0].GetProperty("$ref").GetString();
        refValue.Should().Be($"#/components/schemas/{expectedTargetSchema}");
    }

    private static void AssertStringEnum(JsonElement schemas, string schemaName, string propertyName, string[] expectedValues)
    {
        var prop = schemas.GetProperty(schemaName).GetProperty("properties").GetProperty(propertyName);
        prop.GetProperty("type").GetString().Should().Be("string");
        var actualValues = prop.GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToArray();
        actualValues.Should().BeEquivalentTo(expectedValues);
    }

    private static void AssertStringEnumArray(JsonElement schemas, string schemaName, string propertyName, string[] expectedValues)
    {
        var prop = schemas.GetProperty(schemaName).GetProperty("properties").GetProperty(propertyName);
        prop.GetProperty("type").GetString().Should().Be("array");
        var items = prop.GetProperty("items");
        items.GetProperty("type").GetString().Should().Be("string");
        var actualValues = items.GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToArray();
        actualValues.Should().BeEquivalentTo(expectedValues);
    }
}