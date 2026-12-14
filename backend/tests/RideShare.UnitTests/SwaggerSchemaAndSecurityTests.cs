using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi.Models;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;
using Swashbuckle.AspNetCore.SwaggerGen;
using Xunit;

namespace RideShare.UnitTests;

public class SwaggerSchemaAndSecurityTests
{
    private static readonly Regex OpenApiKeyRegex = new("^[a-zA-Z0-9\\.\\-_]+$", RegexOptions.Compiled);

    [Fact]
    public void FormatSchemaId_PreservesNonGenericFullName_AndProducesOpenApiValidKeys()
    {
        var loginId = ConfigureSwaggerOptions.FormatSchemaId(typeof(Login));
        loginId.Should().Be("RideShare.Application.DTOs.Identity.Login");
        OpenApiKeyRegex.IsMatch(loginId).Should().BeTrue();
    }

    [Fact]
    public void FormatSchemaId_FormatsGenericTypesWithoutIllegalCharacters()
    {
        var pagedAdsId = ConfigureSwaggerOptions.FormatSchemaId(typeof(PagedResult<TransportAdListModel>));
        pagedAdsId.Should().Be("RideShare.Application.DTOs.Common.PagedResult_TransportAdListModel");
        OpenApiKeyRegex.IsMatch(pagedAdsId).Should().BeTrue();

        var nestedGenericId = ConfigureSwaggerOptions.FormatSchemaId(typeof(Dictionary<string, List<int>>));
        OpenApiKeyRegex.IsMatch(nestedGenericId).Should().BeTrue();
        nestedGenericId.Should().NotContain("`").And.NotContain("[").And.NotContain("]");

        var nestedClassId = ConfigureSwaggerOptions.FormatSchemaId(typeof(OuterSample.InnerSample));
        OpenApiKeyRegex.IsMatch(nestedClassId).Should().BeTrue();
        nestedClassId.Should().NotContain("+");

        var arrayId = ConfigureSwaggerOptions.FormatSchemaId(typeof(TransportAdListModel[]));
        OpenApiKeyRegex.IsMatch(arrayId).Should().BeTrue();
        arrayId.Should().EndWith("_Array");
    }

    [Fact]
    public void BearerSecurityOperationFilter_AppliesBearerOnlyToAuthorizedEndpoints()
    {
        var filter = new BearerSecurityOperationFilter();

        var authorizedOp = ApplyFilter(filter, typeof(AuthorizedSampleController), nameof(AuthorizedSampleController.Protected));
        authorizedOp.Security.Should().HaveCount(1);
        authorizedOp.Security![0].Keys.Should().ContainSingle(s => s.Reference.Id == "Bearer");

        var allowAnonymousOverrideOp = ApplyFilter(filter, typeof(AuthorizedSampleController), nameof(AuthorizedSampleController.PublicOverride));
        allowAnonymousOverrideOp.Security.Should().BeEmpty();

        var actionAuthorizedOp = ApplyFilter(filter, typeof(MixedSampleController), nameof(MixedSampleController.ProtectedAction));
        actionAuthorizedOp.Security.Should().HaveCount(1);
        actionAuthorizedOp.Security![0].Keys.Should().ContainSingle(s => s.Reference.Id == "Bearer");

        var unattributedOp = ApplyFilter(filter, typeof(MixedSampleController), nameof(MixedSampleController.AnonymousAction));
        unattributedOp.Security.Should().BeEmpty();
    }

    [Fact]
    public void RequiredPropertiesSchemaFilter_MarksNonNullableApplicationPropertiesRequired_AndIgnoresExternalTypes()
    {
        var filter = new RequiredPropertiesSchemaFilter();
        var options = new SchemaGeneratorOptions { SupportNonNullableReferenceTypes = true };
        var resolver = new JsonSerializerDataContractResolver(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var generator = new SchemaGenerator(options, resolver);

        var appContext = new SchemaFilterContext(typeof(Login), null, null, null);
        var appSchema = new OpenApiSchema
        {
            Type = "object",
            Properties = new Dictionary<string, OpenApiSchema>
            {
                ["email"] = new() { Type = "string", Nullable = false },
                ["password"] = new() { Type = "string", Nullable = false },
                ["deviceName"] = new() { Type = "string", Nullable = true }
            }
        };

        filter.Apply(appSchema, appContext);
        appSchema.Required.Should().BeEquivalentTo(["email", "password"]);

        var externalContext = new SchemaFilterContext(typeof(Microsoft.AspNetCore.Mvc.ProblemDetails), null, null, null);
        var externalSchema = new OpenApiSchema
        {
            Type = "object",
            Properties = new Dictionary<string, OpenApiSchema>
            {
                ["title"] = new() { Type = "string", Nullable = false }
            }
        };

        filter.Apply(externalSchema, externalContext);
        externalSchema.Required.Should().BeNullOrEmpty();
    }

    [Fact]
    public void SignalREventSchemasDocumentFilter_RegistersMatchStatusChangedEventSchema()
    {
        var filter = new SignalREventSchemasDocumentFilter();
        var options = new SchemaGeneratorOptions
        {
            SupportNonNullableReferenceTypes = true,
            SchemaIdSelector = ConfigureSwaggerOptions.FormatSchemaId
        };
        var generator = new SchemaGenerator(
            options,
            new JsonSerializerDataContractResolver(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        var repo = new SchemaRepository();
        var doc = new OpenApiDocument();
        var context = new DocumentFilterContext(Array.Empty<ApiDescription>(), generator, repo);

        filter.Apply(doc, context);

        var schemaId = ConfigureSwaggerOptions.FormatSchemaId(typeof(MatchStatusChangedEvent));
        repo.Schemas.Should().ContainKey(schemaId);
        repo.Schemas[schemaId].Properties.Keys.Should().Contain(["transportId", "transportNeedId", "transportOfferId", "status", "occurredAtUtc"]);
    }

    [Fact]
    public void IdempotencyHeaderOperationFilter_DocumentsHeaderForIdempotentAndValidateOnlyActions()
    {
        var filter = new IdempotencyHeaderOperationFilter();

        var idempotentOp = ApplyFilter(filter, typeof(IdempotencySampleController), nameof(IdempotencySampleController.FullIdempotent));
        var fullParam = idempotentOp.Parameters.Should().ContainSingle(p => p.Name == IdempotencyHeaders.Key).Subject;
        fullParam.In.Should().Be(ParameterLocation.Header);
        fullParam.Required.Should().BeFalse();
        fullParam.Schema.Type.Should().Be("string");
        fullParam.Schema.MaxLength.Should().Be(IdempotencyHeaders.MaxKeyLength);
        idempotentOp.Responses.Should().ContainKey("409");

        var validateOnlyOp = ApplyFilter(filter, typeof(IdempotencySampleController), nameof(IdempotencySampleController.ValidateOnly));
        var validateParam = validateOnlyOp.Parameters.Should().ContainSingle(p => p.Name == IdempotencyHeaders.Key).Subject;
        validateParam.In.Should().Be(ParameterLocation.Header);
        validateParam.Required.Should().BeFalse();
        validateParam.Schema.Type.Should().Be("string");
        validateParam.Schema.MaxLength.Should().Be(IdempotencyHeaders.MaxKeyLength);
        validateOnlyOp.Responses.Should().NotContainKey("409");

        var plainOp = ApplyFilter(filter, typeof(IdempotencySampleController), nameof(IdempotencySampleController.PlainAction));
        plainOp.Parameters.Should().BeEmpty();
        plainOp.Responses.Should().NotContainKey("409");
    }

    private static OpenApiOperation ApplyFilter(IOperationFilter filter, Type controllerType, string methodName)
    {
        var methodInfo = controllerType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static)!;
        var metadata = new List<object>();
        metadata.AddRange(controllerType.GetCustomAttributes(inherit: true));
        metadata.AddRange(methodInfo.GetCustomAttributes(inherit: true));

        var apiDescription = new ApiDescription
        {
            ActionDescriptor = new ActionDescriptor
            {
                EndpointMetadata = metadata
            }
        };

        var context = new OperationFilterContext(
            apiDescription,
            new SchemaGenerator(new SchemaGeneratorOptions(), new JsonSerializerDataContractResolver(new System.Text.Json.JsonSerializerOptions())),
            new SchemaRepository(),
            methodInfo);

        var operation = new OpenApiOperation();
        filter.Apply(operation, context);
        return operation;
    }

    private sealed class OuterSample
    {
        public sealed class InnerSample;
    }

    [Authorize]
    private sealed class AuthorizedSampleController
    {
        public static void Protected() { }

        [AllowAnonymous]
        public static void PublicOverride() { }
    }

    private sealed class MixedSampleController
    {
        [Authorize]
        public static void ProtectedAction() { }

        public static void AnonymousAction() { }
    }

    private sealed class IdempotencySampleController
    {
        [Idempotent]
        public static void FullIdempotent() { }

        [ValidateIdempotencyKey]
        public static void ValidateOnly() { }

        public static void PlainAction() { }
    }
}