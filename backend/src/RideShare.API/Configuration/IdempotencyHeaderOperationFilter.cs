using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Documents the optional <c>Idempotency-Key</c> header parameter on endpoints decorated with
/// <see cref="IdempotentAttribute"/> or <see cref="ValidateIdempotencyKeyAttribute"/>, and documents
/// the <c>409 Conflict</c> response on <see cref="IdempotentAttribute"/> endpoints.
/// </summary>
public sealed class IdempotencyHeaderOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var hasIdempotent = HasAttribute<IdempotentAttribute>(context);
        var hasValidateIdempotencyKey = HasAttribute<ValidateIdempotencyKeyAttribute>(context);

        if (!hasIdempotent && !hasValidateIdempotencyKey)
        {
            return;
        }

        operation.Parameters ??= new List<OpenApiParameter>();
        var alreadyDeclared = operation.Parameters.Any(p =>
            p.In == ParameterLocation.Header
            && string.Equals(p.Name, IdempotencyHeaders.Key, StringComparison.OrdinalIgnoreCase));

        if (!alreadyDeclared)
        {
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = IdempotencyHeaders.Key,
                In = ParameterLocation.Header,
                Required = false,
                Description = "Optional client-generated idempotency key (max 128 characters) to safely deduplicate retried requests.",
                Schema = new OpenApiSchema
                {
                    Type = "string",
                    MaxLength = IdempotencyHeaders.MaxKeyLength
                }
            });
        }

        if (!hasIdempotent)
        {
            return;
        }

        operation.Responses ??= new OpenApiResponses();
        if (!operation.Responses.ContainsKey("409"))
        {
            var problemSchema = context.SchemaGenerator.GenerateSchema(typeof(ProblemDetails), context.SchemaRepository);
            operation.Responses["409"] = new OpenApiResponse
            {
                Description = "Conflict (in-progress or mismatched idempotency key payload).",
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/problem+json"] = new OpenApiMediaType
                    {
                        Schema = problemSchema
                    }
                }
            };
        }
    }

    private static bool HasAttribute<TAttribute>(OperationFilterContext context) where TAttribute : Attribute =>
        (context.ApiDescription?.ActionDescriptor?.EndpointMetadata?.OfType<TAttribute>().Any() ?? false)
        || (context.MethodInfo?.GetCustomAttributes(typeof(TAttribute), inherit: true).Length ?? 0) > 0;
}