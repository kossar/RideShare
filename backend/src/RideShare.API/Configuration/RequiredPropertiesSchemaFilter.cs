using Microsoft.OpenApi.Models;
using RideShare.Application.DTOs.Common;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Marks non-nullable properties on <c>RideShare.Application</c> DTO schemas as <c>required</c> in OpenAPI.
/// </summary>
public sealed class RequiredPropertiesSchemaFilter : ISchemaFilter
{
    private static readonly System.Reflection.Assembly ApplicationAssembly = typeof(Message).Assembly;

    /// <inheritdoc />
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type.Assembly != ApplicationAssembly || schema.Properties is not { Count: > 0 })
        {
            return;
        }

        schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
        foreach (var (propertyName, propertySchema) in schema.Properties)
        {
            if (!propertySchema.Nullable)
            {
                schema.Required.Add(propertyName);
            }
        }
    }
}