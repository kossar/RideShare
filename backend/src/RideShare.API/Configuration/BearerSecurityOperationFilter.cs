using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Applies the <c>Bearer</c> security requirement only to operations that require authorization.
/// </summary>
public sealed class BearerSecurityOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var endpointMetadata = context.ApiDescription.ActionDescriptor?.EndpointMetadata;
        var methodInfo = context.MethodInfo;
        var declaringType = methodInfo?.DeclaringType;

        var hasAllowAnonymous =
            (endpointMetadata?.OfType<IAllowAnonymous>().Any() ?? false)
            || (methodInfo?.GetCustomAttributes(inherit: true).OfType<IAllowAnonymous>().Any() ?? false)
            || (declaringType?.GetCustomAttributes(inherit: true).OfType<IAllowAnonymous>().Any() ?? false);

        if (hasAllowAnonymous)
        {
            return;
        }

        var hasAuthorize =
            (endpointMetadata?.OfType<IAuthorizeData>().Any() ?? false)
            || (methodInfo?.GetCustomAttributes(inherit: true).OfType<IAuthorizeData>().Any() ?? false)
            || (declaringType?.GetCustomAttributes(inherit: true).OfType<IAuthorizeData>().Any() ?? false);

        if (!hasAuthorize)
        {
            return;
        }

        operation.Security ??= new List<OpenApiSecurityRequirement>();
        var alreadyHasBearer = operation.Security.Any(req =>
            req.Keys.Any(scheme => scheme.Reference?.Id == "Bearer"));

        if (!alreadyHasBearer)
        {
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference
                        {
                            Type = ReferenceType.SecurityScheme,
                            Id = "Bearer"
                        }
                    },
                    Array.Empty<string>()
                }
            });
        }
    }
}