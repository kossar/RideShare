using System.Reflection;
using Asp.Versioning.ApiExplorer;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RideShare.API.Configuration;

/// <summary>
/// Swagger configuration options.
/// </summary>
public class ConfigureSwaggerOptions : IConfigureOptions<SwaggerGenOptions>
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

        options.CustomSchemaIds(type => type.FullName);
        options.SupportNonNullableReferenceTypes();
        options.UseAllOfToExtendReferenceSchemas();
        options.UseInlineDefinitionsForEnums();
        options.CustomOperationIds(apiDesc =>
        {
            var controller = apiDesc.ActionDescriptor.RouteValues.TryGetValue("controller", out var ctrl)
                ? ctrl
                : null;
            if (apiDesc.TryGetMethodInfo(out var methodInfo) && !string.IsNullOrWhiteSpace(controller))
            {
                return $"{controller}_{methodInfo.Name}";
            }

            return null;
        });
        options.SchemaFilter<OpenApiStringEnumFilter>();
        options.ParameterFilter<OpenApiStringEnumFilter>();
        options.OperationFilter<ProblemDetailsResponseFilter>();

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

        options.AddSecurityRequirement(new OpenApiSecurityRequirement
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
                new List<string>()
            }
        });
    }
}