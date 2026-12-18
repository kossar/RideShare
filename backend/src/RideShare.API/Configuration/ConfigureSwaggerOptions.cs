using System.Reflection;
using System.Text.RegularExpressions;
using Asp.Versioning.ApiExplorer;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Swagger configuration options.
/// </summary>
public partial class ConfigureSwaggerOptions : IConfigureOptions<SwaggerGenOptions>
{
    private readonly IApiVersionDescriptionProvider _provider;

    /// <summary>
    /// Initializes a new instance of <see cref="ConfigureSwaggerOptions"/>.
    /// </summary>
    /// <param name="provider">API version description provider.</param>
    public ConfigureSwaggerOptions(IApiVersionDescriptionProvider provider)
    {
        _provider = provider;
    }

    /// <summary>
    /// Configures Swagger generation options for all API versions.
    /// </summary>
    /// <param name="options">SwaggerGenOptions instance.</param>
    public void Configure(SwaggerGenOptions options)
    {
        foreach (var apiVersionDescription in _provider.ApiVersionDescriptions)
        {
            options.SwaggerDoc(
                apiVersionDescription.GroupName,
                new OpenApiInfo
                {
                    Title = $"RideShare API {apiVersionDescription.ApiVersion}",
                    Version = apiVersionDescription.ApiVersion.ToString()
                }
            );
        }

        var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
        var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
        if (File.Exists(xmlPath))
        {
            options.IncludeXmlComments(xmlPath);
        }

        options.CustomSchemaIds(FormatSchemaId);
        options.SupportNonNullableReferenceTypes();
        options.UseAllOfToExtendReferenceSchemas();
        options.UseInlineDefinitionsForEnums();
        options.CustomOperationIds(apiDesc =>
        {
            var groupTag = apiDesc.ActionDescriptor.EndpointMetadata
                .OfType<Microsoft.AspNetCore.Http.Metadata.ITagsMetadata>()
                .SelectMany(m => m.Tags)
                .FirstOrDefault();
            var controller = !string.IsNullOrWhiteSpace(groupTag)
                ? groupTag
                : apiDesc.ActionDescriptor.RouteValues.TryGetValue("controller", out var ctrl)
                    ? ctrl
                    : null;
            if (apiDesc.TryGetMethodInfo(out var methodInfo) && !string.IsNullOrWhiteSpace(controller))
            {
                return $"{controller}_{methodInfo.Name}";
            }

            return null;
        });
        options.SchemaFilter<OpenApiStringEnumFilter>();
        options.SchemaFilter<RequiredPropertiesSchemaFilter>();
        options.SchemaFilter<ProblemDetailsExtensionsSchemaFilter>();
        options.ParameterFilter<OpenApiStringEnumFilter>();
        options.OperationFilter<IdempotencyHeaderOperationFilter>();
        options.OperationFilter<RequiredRequestBodyOperationFilter>();
        options.OperationFilter<ProblemDetailsResponseFilter>();
        options.OperationFilter<BearerSecurityOperationFilter>();
        options.DocumentFilter<SignalREventSchemasDocumentFilter>();
        const string apiDateInputDescription =
            "ISO-8601 date-time with explicit UTC offset (e.g. '2026-12-20T00:00:00Z', '2026-12-20T00:00:00+00:00', or '2026-12-20T00:00:00+02:00') " +
            "or UTC date-only 'yyyy-MM-dd'. When used as an upper bound (toDate), both 'yyyy-MM-dd' and midnight timestamps " +
            "('T00:00:00' at any UTC offset, including 'Z' / '+00:00') represent an inclusive whole 24-hour calendar day; " +
            "non-midnight timestamps are treated as exact inclusive instants.";
        options.MapType<RideShare.Application.Common.ApiDateInput>(() => new OpenApiSchema
        {
            Type = "string",
            Format = "date-time",
            Description = apiDateInputDescription
        });
        options.MapType<RideShare.Application.Common.ApiDateInput?>(() => new OpenApiSchema
        {
            Type = "string",
            Format = "date-time",
            Nullable = true,
            Description = apiDateInputDescription
        });

        options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
        {
            Description =
                "JWT Authorization header using the Bearer scheme.\r\n<br>" +
                "Enter your JWT access token (obtained from <i>account/login</i>, <i>account/register</i>, or <i>account/refresh</i>).",
            Name = "Authorization",
            In = ParameterLocation.Header,
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT"
        });
    }

    internal static string FormatSchemaId(Type type)
    {
        var formatted = FormatTypeName(type, includeNamespace: true);
        return InvalidSchemaIdCharsRegex().Replace(formatted, "_");
    }

    private static string FormatTypeName(Type type, bool includeNamespace)
    {
        if (type.IsArray)
        {
            var elementType = type.GetElementType() ?? typeof(object);
            return $"{FormatTypeName(elementType, includeNamespace)}_Array";
        }

        if (!type.IsGenericType)
        {
            var rawName = includeNamespace ? (type.FullName ?? type.Name) : type.Name;
            return rawName.Replace('+', '.');
        }

        var genericDef = type.GetGenericTypeDefinition();
        var baseName = includeNamespace
            ? (genericDef.FullName ?? genericDef.Name)
            : genericDef.Name;

        var backtickIndex = baseName.IndexOf('`');
        if (backtickIndex >= 0)
        {
            baseName = baseName[..backtickIndex];
        }

        baseName = baseName.Replace('+', '.');
        var typeArgs = type.GetGenericArguments()
            .Select(arg => FormatTypeName(arg, includeNamespace: false));

        return $"{baseName}_{string.Join("_", typeArgs)}";
    }

    [GeneratedRegex("[^a-zA-Z0-9\\.\\-_]", RegexOptions.CultureInvariant)]
    private static partial Regex InvalidSchemaIdCharsRegex();
}