using System.Reflection;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using RideShare.Application.Common;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Populates OpenAPI <c>enum</c> values on string DTO properties and parameters annotated with <see cref="OpenApiStringEnumAttribute"/>.
/// </summary>
public sealed class OpenApiStringEnumFilter : ISchemaFilter, IParameterFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        var attribute = context.MemberInfo?.GetCustomAttribute<OpenApiStringEnumAttribute>();
        if (attribute == null || attribute.Values.Count == 0)
        {
            return;
        }

        ApplyEnumValues(schema, attribute.Values);
    }

    /// <inheritdoc />
    public void Apply(OpenApiParameter parameter, ParameterFilterContext context)
    {
        var attribute = context.ParameterInfo?.GetCustomAttribute<OpenApiStringEnumAttribute>()
            ?? context.PropertyInfo?.GetCustomAttribute<OpenApiStringEnumAttribute>();
        if (attribute == null || attribute.Values.Count == 0 || parameter.Schema == null)
        {
            return;
        }

        ApplyEnumValues(parameter.Schema, attribute.Values);
    }

    private static void ApplyEnumValues(OpenApiSchema schema, IReadOnlyList<string> values)
    {
        var targetSchema = string.Equals(schema.Type, "array", StringComparison.Ordinal) && schema.Items != null
            ? schema.Items
            : schema;

        targetSchema.Type = "string";
        targetSchema.Enum = values
            .Select(v => (IOpenApiAny)new OpenApiString(v))
            .ToList();
    }
}