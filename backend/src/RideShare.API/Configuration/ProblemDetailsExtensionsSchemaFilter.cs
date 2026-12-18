using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using RideShare.Application.DTOs.Common;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Documents the runtime <c>code</c>, <c>traceId</c>, and <c>correlationId</c> extensions added by
/// <see cref="ApiProblemDetails.Enrich"/> on RFC 7807 <see cref="ProblemDetails"/> and
/// <see cref="ValidationProblemDetails"/> OpenAPI schemas, and registers the <see cref="ApiErrorCodes"/> string enum schema.
/// </summary>
public sealed class ProblemDetailsExtensionsSchemaFilter : ISchemaFilter
{
    internal static readonly string ApiErrorCodesSchemaId =
        ConfigureSwaggerOptions.FormatSchemaId(typeof(ApiErrorCodes));

    private static readonly IReadOnlyList<string> ErrorCodeValues = GetAllApiErrorCodes();

    /// <inheritdoc />
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (!typeof(ProblemDetails).IsAssignableFrom(context.Type))
        {
            return;
        }

        if (!context.SchemaRepository.Schemas.ContainsKey(ApiErrorCodesSchemaId))
        {
            context.SchemaRepository.AddDefinition(ApiErrorCodesSchemaId, CreateApiErrorCodesSchema());
        }

        schema.Properties ??= new Dictionary<string, OpenApiSchema>(StringComparer.Ordinal);

        schema.Properties.TryAdd("code", new OpenApiSchema
        {
            AllOf =
            [
                new OpenApiSchema
                {
                    Reference = new OpenApiReference
                    {
                        Type = ReferenceType.Schema,
                        Id = ApiErrorCodesSchemaId
                    }
                }
            ],
            Nullable = true,
            Description = "Machine-readable API error code."
        });

        schema.Properties.TryAdd("traceId", new OpenApiSchema
        {
            Type = "string",
            Nullable = true,
            Description = "Distributed trace identifier for diagnostics."
        });

        schema.Properties.TryAdd("correlationId", new OpenApiSchema
        {
            Type = "string",
            Nullable = true,
            Description = "Request correlation identifier for diagnostics."
        });
    }

    internal static IReadOnlyList<string> GetAllApiErrorCodes() =>
        typeof(ApiErrorCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(string))
            .Select(f => f.GetRawConstantValue() as string)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToArray();

    private static OpenApiSchema CreateApiErrorCodesSchema() => new()
    {
        Type = "string",
        Description = "Machine-readable error codes returned in RFC 7807 ProblemDetails responses.",
        Enum = ErrorCodeValues
            .Select(v => (IOpenApiAny)new OpenApiString(v))
            .ToList()
    };
}