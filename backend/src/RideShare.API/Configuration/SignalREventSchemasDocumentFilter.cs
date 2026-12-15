using Microsoft.OpenApi.Models;
using RideShare.Application.DTOs.Transport;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Registers SignalR event payload schemas in OpenAPI <c>components/schemas</c> so mobile and web codegen include them.
/// </summary>
public sealed class SignalREventSchemasDocumentFilter : IDocumentFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        context.SchemaGenerator.GenerateSchema(typeof(MatchStatusChangedEvent), context.SchemaRepository);
        context.SchemaGenerator.GenerateSchema(typeof(RideCheckInUpdatedEvent), context.SchemaRepository);
        context.SchemaGenerator.GenerateSchema(typeof(RideLocationUpdatedEvent), context.SchemaRepository);
    }
}