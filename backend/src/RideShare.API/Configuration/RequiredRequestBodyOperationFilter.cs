using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Sets <see cref="OpenApiRequestBody.Required"/> to <see langword="true"/> when an operation's
/// bound body or form parameter is non-nullable and does not specify
/// <see cref="EmptyBodyBehavior.Allow"/>.
/// </summary>
public sealed class RequiredRequestBodyOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.RequestBody is null || context.ApiDescription is null)
        {
            return;
        }

        var bodyOrFormParams = context.ApiDescription.ParameterDescriptions
            .Where(p => p.Source == BindingSource.Body
                || p.Source == BindingSource.Form
                || p.Source == BindingSource.FormFile)
            .ToList();

        if (bodyOrFormParams.Count == 0)
        {
            return;
        }

        var methodParameters = context.MethodInfo?.GetParameters();
        var nullabilityContext = new NullabilityInfoContext();

        foreach (var paramDesc in bodyOrFormParams)
        {
            if (IsMandatoryRequestBodyParameter(paramDesc, methodParameters, nullabilityContext))
            {
                operation.RequestBody.Required = true;
                return;
            }
        }
    }

    private static bool IsMandatoryRequestBodyParameter(
        ApiParameterDescription paramDesc,
        ParameterInfo[]? methodParameters,
        NullabilityInfoContext nullabilityContext)
    {
        if (paramDesc.ParameterDescriptor?.BindingInfo?.EmptyBodyBehavior == EmptyBodyBehavior.Allow)
        {
            return false;
        }

        // For complex [FromForm] DTOs, ApiExplorer emits one ApiParameterDescription per DTO property.
        if ((paramDesc.Source == BindingSource.Form || paramDesc.Source == BindingSource.FormFile)
            && paramDesc.ModelMetadata?.ContainerType is { } containerType
            && !string.IsNullOrEmpty(paramDesc.ModelMetadata.PropertyName))
        {
            var propertyInfo = containerType.GetProperty(paramDesc.ModelMetadata.PropertyName);
            if (propertyInfo is not null)
            {
                return IsMandatoryProperty(propertyInfo, nullabilityContext);
            }
        }

        var parameterInfo = ResolveParameterInfo(paramDesc, methodParameters);
        if (parameterInfo is not null)
        {
            var fromBody = parameterInfo.GetCustomAttribute<FromBodyAttribute>();
            if (fromBody?.EmptyBodyBehavior == EmptyBodyBehavior.Allow)
            {
                return false;
            }

            if (parameterInfo.GetCustomAttribute<RequiredAttribute>() is not null)
            {
                return true;
            }

            if (parameterInfo.HasDefaultValue && parameterInfo.DefaultValue is null)
            {
                return false;
            }

            var paramType = parameterInfo.ParameterType;
            if (Nullable.GetUnderlyingType(paramType) is not null)
            {
                return false;
            }

            if (!paramType.IsValueType)
            {
                var nullability = nullabilityContext.Create(parameterInfo);
                if (nullability.WriteState == NullabilityState.Nullable)
                {
                    return false;
                }
            }

            return true;
        }

        if (paramDesc.Type is not null && Nullable.GetUnderlyingType(paramDesc.Type) is not null)
        {
            return false;
        }

        return paramDesc.IsRequired;
    }

    private static bool IsMandatoryProperty(
        PropertyInfo propertyInfo,
        NullabilityInfoContext nullabilityContext)
    {
        if (propertyInfo.GetCustomAttribute<RequiredAttribute>() is not null)
        {
            return true;
        }

        var propType = propertyInfo.PropertyType;
        if (Nullable.GetUnderlyingType(propType) is not null)
        {
            return false;
        }

        if (!propType.IsValueType)
        {
            var nullability = nullabilityContext.Create(propertyInfo);
            if (nullability.WriteState == NullabilityState.Nullable)
            {
                return false;
            }
        }

        return true;
    }

    private static ParameterInfo? ResolveParameterInfo(
        ApiParameterDescription paramDesc,
        ParameterInfo[]? methodParameters)
    {
        if (paramDesc.ParameterDescriptor is ControllerParameterDescriptor controllerParam)
        {
            return controllerParam.ParameterInfo;
        }

        if (methodParameters is null || string.IsNullOrEmpty(paramDesc.Name))
        {
            return null;
        }

        return Array.Find(
            methodParameters,
            p => string.Equals(p.Name, paramDesc.Name, StringComparison.OrdinalIgnoreCase));
    }
}