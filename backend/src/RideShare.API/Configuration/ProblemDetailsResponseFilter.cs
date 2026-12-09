using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Normalizes 4xx/5xx RFC 7807 error responses in the OpenAPI document to use <c>application/problem+json</c>.
/// </summary>
public sealed class ProblemDetailsResponseFilter : IOperationFilter
{
    private const string ProblemJsonMediaType = "application/problem+json";

    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.Responses == null)
        {
            return;
        }

        foreach (var (statusCode, response) in operation.Responses)
        {
            if (statusCode.Length == 0 || (statusCode[0] != '4' && statusCode[0] != '5'))
            {
                continue;
            }

            if (response.Content == null || response.Content.Count == 0)
            {
                continue;
            }

            if (response.Content.ContainsKey(ProblemJsonMediaType))
            {
                continue;
            }

            var mediaType = response.Content.TryGetValue("application/json", out var jsonMediaType)
                ? jsonMediaType
                : response.Content.Values.First();

            response.Content.Clear();
            response.Content[ProblemJsonMediaType] = mediaType;
        }
    }
}