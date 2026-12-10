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

    private static OpenApiOperation ApplyFilter(BearerSecurityOperationFilter filter, Type controllerType, string methodName)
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
}