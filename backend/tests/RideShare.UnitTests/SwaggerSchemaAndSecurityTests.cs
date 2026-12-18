using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.OpenApi.Any;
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
    public void ProblemDetailsExtensionsSchemaFilter_DocumentsExtensionsAndApiErrorCodes_OnProblemDetailsSchemas()
    {
        var filter = new ProblemDetailsExtensionsSchemaFilter();
        var repo = new SchemaRepository();
        var expectedCodes = ProblemDetailsExtensionsSchemaFilter.GetAllApiErrorCodes();

        // Non-ProblemDetails types are ignored without mutating schema or repository
        var nonProblemSchema = new OpenApiSchema { Type = "object", Properties = new Dictionary<string, OpenApiSchema>() };
        filter.Apply(nonProblemSchema, new SchemaFilterContext(typeof(Login), null, repo, null));
        nonProblemSchema.Properties.Should().BeEmpty();
        repo.Schemas.Should().BeEmpty();

        foreach (var problemType in new[] { typeof(ProblemDetails), typeof(ValidationProblemDetails) })
        {
            var schema = new OpenApiSchema
            {
                Type = "object",
                Properties = new Dictionary<string, OpenApiSchema>
                {
                    ["title"] = new() { Type = "string", Nullable = true }
                }
            };

            filter.Apply(schema, new SchemaFilterContext(problemType, null, repo, null));

            schema.Required.Should().BeNullOrEmpty();
            schema.Properties.Should().ContainKeys("code", "traceId", "correlationId");

            var codeProp = schema.Properties["code"];
            codeProp.Nullable.Should().BeTrue();
            codeProp.AllOf.Should().ContainSingle();
            codeProp.AllOf[0].Reference.Id.Should().Be(ProblemDetailsExtensionsSchemaFilter.ApiErrorCodesSchemaId);

            schema.Properties["traceId"].Type.Should().Be("string");
            schema.Properties["traceId"].Nullable.Should().BeTrue();

            schema.Properties["correlationId"].Type.Should().Be("string");
            schema.Properties["correlationId"].Nullable.Should().BeTrue();
        }

        repo.Schemas.Should().ContainKey(ProblemDetailsExtensionsSchemaFilter.ApiErrorCodesSchemaId);
        var errorCodesSchema = repo.Schemas[ProblemDetailsExtensionsSchemaFilter.ApiErrorCodesSchemaId];
        errorCodesSchema.Type.Should().Be("string");
        errorCodesSchema.Enum.OfType<OpenApiString>().Select(s => s.Value)
            .Should().BeEquivalentTo(expectedCodes);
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

    [Fact]
    public void RequiredRequestBodyOperationFilter_SetsRequiredOnlyForMandatoryBodyAndFormParameters()
    {
        var filter = new RequiredRequestBodyOperationFilter();

        var mandatoryBodyOp = ApplyBodyFilter(
            filter,
            typeof(RequestBodySampleController),
            nameof(RequestBodySampleController.MandatoryBody),
            BindingSource.Body);
        mandatoryBodyOp.RequestBody!.Required.Should().BeTrue();

        var mandatoryFormFileOp = ApplyBodyFilter(
            filter,
            typeof(RequestBodySampleController),
            nameof(RequestBodySampleController.MandatoryFormFile),
            BindingSource.FormFile);
        mandatoryFormFileOp.RequestBody!.Required.Should().BeTrue();

        var emptyBodyAllowedOp = ApplyBodyFilter(
            filter,
            typeof(RequestBodySampleController),
            nameof(RequestBodySampleController.EmptyBodyAllowed),
            BindingSource.Body);
        emptyBodyAllowedOp.RequestBody!.Required.Should().BeFalse();

        var nullableBodyOp = ApplyBodyFilter(
            filter,
            typeof(RequestBodySampleController),
            nameof(RequestBodySampleController.NullableBody),
            BindingSource.Body);
        nullableBodyOp.RequestBody!.Required.Should().BeFalse();

        var nullableFormFileOp = ApplyBodyFilter(
            filter,
            typeof(RequestBodySampleController),
            nameof(RequestBodySampleController.NullableFormFile),
            BindingSource.FormFile);
        nullableFormFileOp.RequestBody!.Required.Should().BeFalse();
    }

    private static OpenApiOperation ApplyBodyFilter(
        RequiredRequestBodyOperationFilter filter,
        Type controllerType,
        string methodName,
        BindingSource bindingSource)
    {
        var methodInfo = controllerType.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static)!;
        var paramInfo = methodInfo.GetParameters()[0];
        var fromBody = paramInfo.GetCustomAttribute<FromBodyAttribute>();

        var apiDescription = new ApiDescription
        {
            ActionDescriptor = new ActionDescriptor
            {
                EndpointMetadata = new List<object>()
            }
        };
        apiDescription.ParameterDescriptions.Add(new ApiParameterDescription
        {
            Name = paramInfo.Name!,
            Source = bindingSource,
            Type = paramInfo.ParameterType,
            ParameterDescriptor = new ControllerParameterDescriptor
            {
                Name = paramInfo.Name!,
                ParameterType = paramInfo.ParameterType,
                ParameterInfo = paramInfo,
                BindingInfo = fromBody is not null
                    ? new BindingInfo
                    {
                        BindingSource = bindingSource,
                        EmptyBodyBehavior = fromBody.EmptyBodyBehavior
                    }
                    : new BindingInfo { BindingSource = bindingSource }
            }
        });

        var context = new OperationFilterContext(
            apiDescription,
            new SchemaGenerator(new SchemaGeneratorOptions(), new JsonSerializerDataContractResolver(new System.Text.Json.JsonSerializerOptions())),
            new SchemaRepository(),
            methodInfo);

        var operation = new OpenApiOperation
        {
            RequestBody = new OpenApiRequestBody()
        };
        filter.Apply(operation, context);
        return operation;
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

    private sealed class RequestBodySampleController
    {
        public static void MandatoryBody([FromBody] Login dto) { }

        public static void MandatoryFormFile([Required] IFormFile file) { }

        public static void EmptyBodyAllowed([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogoutRequest? dto = null) { }

        public static void NullableBody([FromBody] LogoutRequest? dto = null) { }

        public static void NullableFormFile(IFormFile? file = null) { }
    }
}