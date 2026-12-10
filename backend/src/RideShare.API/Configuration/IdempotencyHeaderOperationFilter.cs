using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Documents the optional <c>Idempotency-Key</c> header parameter and <c>409 Conflict</c> response
/// on endpoints decorated with <see cref="IdempotentAttribute"/>.
/// </summary>
public sealed class IdempotencyHeaderOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var hasIdempotent = (context.MethodInfo?
            .GetCustomAttributes(typeof(IdempotentAttribute), inherit: true)
            .Length ?? 0) > 0;

        if (!hasIdempotent)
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
}