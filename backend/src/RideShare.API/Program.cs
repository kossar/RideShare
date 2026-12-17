using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RideShare.API.Configuration;
using RideShare.API.Health;
using RideShare.API.Hubs;
using RideShare.API.Middleware;
using RideShare.API.Services;
using RideShare.Application;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Identity;
using RideShare.Infrastructure;
using RideShare.Infrastructure.Persistence;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, loggerConfig) =>
{
    loggerConfig
        .MinimumLevel.Information()
        .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
        .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Service", "RideShare.API")
        .WriteTo.Console(new CompactJsonFormatter());
});

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddApplication();
builder.Services.AddDeepLinks(builder.Configuration);
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SignalRConnectionRegistry>();
builder.Services.AddSingleton<IRealtimeSessionRevoker>(sp => sp.GetRequiredService<SignalRConnectionRegistry>());
builder.Services.AddSingleton<SignalRSessionValidationFilter>();
builder.Services.AddScoped<TokenSessionValidator>();
builder.Services.AddScoped<IRealtimeNotifier, SignalRRealtimeNotifier>();
builder.Services.AddScoped<IdempotencyFilter>();
builder.Services.AddSignalR(options =>
    {
        options.AddFilter<SignalRSessionValidationFilter>();
    })
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddDatabaseDeveloperPageExceptionFilter();
}

builder.Services.AddResponseCompression(options =>
{
    // Safe for HTTPS: stateless Bearer-JWT JSON API without ambient cookie auth or reflected HTML secrets.
    options.EnableForHttps = true;
});

var jwtKey = builder.Configuration["JWT:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || Encoding.UTF8.GetByteCount(jwtKey) < 32)
{
    throw new InvalidOperationException(
        "JWT:Key must be configured via dotnet user-secrets or environment variable JWT__Key and be at least 32 bytes long.");
}

var jwtIssuer = builder.Configuration["JWT:Issuer"];
if (string.IsNullOrWhiteSpace(jwtIssuer))
{
    throw new InvalidOperationException(
        "JWT:Issuer must be configured in appsettings or environment variable JWT__Issuer.");
}

var jwtAudience = JwtOptions.ResolveAudience(jwtIssuer, builder.Configuration["JWT:Audience"]);

builder.Services
    .AddIdentity<User, Role>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireNonAlphanumeric = false;
        options.User.RequireUniqueEmail = true;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.SaveToken = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.Zero
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var sessionValidator = context.HttpContext.RequestServices.GetRequiredService<TokenSessionValidator>();
                var validation = await sessionValidator.ValidateAsync(
                    context.Principal,
                    context.HttpContext.RequestAborted);
                if (!validation.IsValid)
                {
                    context.Fail(validation.FailureReason!);
                }
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                if (context.Response.HasStarted)
                {
                    return;
                }

                context.Response.Headers.WWWAuthenticate = "Bearer";
                await ApiProblemDetails.WriteProblemAsync(
                    context.HttpContext,
                    StatusCodes.Status401Unauthorized,
                    "Authentication is required to access this resource.",
                    ApiErrorCodes.Unauthorized,
                    cancellationToken: context.HttpContext.RequestAborted);
            },
            OnForbidden = async context =>
            {
                if (context.Response.HasStarted)
                {
                    return;
                }

                await ApiProblemDetails.WriteProblemAsync(
                    context.HttpContext,
                    StatusCodes.Status403Forbidden,
                    "You do not have permission to access this resource.",
                    ApiErrorCodes.Forbidden,
                    cancellationToken: context.HttpContext.RequestAborted);
            }
        };
    });

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 2;

    var knownProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>();
    if (knownProxies != null)
    {
        foreach (var proxy in knownProxies)
        {
            if (IPAddress.TryParse(proxy, out var ip))
            {
                options.KnownProxies.Add(ip);
            }
        }
    }
});

var rateLimitingEnabled = builder.Configuration.GetValue("RateLimiting:Enabled", true);

static (int PermitLimit, int WindowSeconds) ReadRateLimitSettings(
    IConfiguration configuration,
    string prefix,
    int defaultPermitLimit,
    int defaultWindowSeconds) => (
    Math.Max(1, configuration.GetValue($"RateLimiting:{prefix}PermitLimit", defaultPermitLimit)),
    Math.Max(1, configuration.GetValue($"RateLimiting:{prefix}WindowSeconds", defaultWindowSeconds)));

var rateLimitPolicies = new Dictionary<string, (int PermitLimit, int WindowSeconds)>(StringComparer.Ordinal)
{
    ["auth"] = ReadRateLimitSettings(builder.Configuration, "Auth", 10, 60),
    ["geocode"] = ReadRateLimitSettings(builder.Configuration, "Geocode", 30, 60),
    ["chat"] = ReadRateLimitSettings(builder.Configuration, "Chat", 30, 60),
    ["write"] = ReadRateLimitSettings(builder.Configuration, "Write", 20, 60),
    ["live-location"] = ReadRateLimitSettings(builder.Configuration, "LiveLocation", 30, 60)
};

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        var retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
            ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
            : 60;

        context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        await ApiProblemDetails.WriteProblemAsync(
            context.HttpContext,
            StatusCodes.Status429TooManyRequests,
            "Too many requests. Please try again later.",
            ApiErrorCodes.RateLimitExceeded,
            cancellationToken: cancellationToken);
    };

    foreach (var (policyName, settings) in rateLimitPolicies)
    {
        options.AddPolicy(policyName, httpContext =>
        {
            if (!rateLimitingEnabled)
            {
                return RateLimitPartition.GetNoLimiter("disabled");
            }

            var endpoint = httpContext.GetEndpoint();
            // UseAuthentication runs before UseRateLimiter and populates User even on anonymous routes;
            // force IP partitioning for the auth policy and anonymous endpoints so Bearer tokens cannot rotate buckets.
            var isAnonymousEndpoint =
                endpoint?.Metadata.GetMetadata<IAllowAnonymous>() != null
                || endpoint?.Metadata.GetMetadata<IAuthorizeData>() == null;
            var useIpPartition =
                string.Equals(policyName, "auth", StringComparison.Ordinal)
                || isAnonymousEndpoint;

            var userId = useIpPartition ? null : httpContext.User.GetUserId();
            var principalKey = userId.HasValue
                ? $"user:{userId.Value:N}"
                : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
            var actionName = endpoint?.DisplayName ?? policyName;
            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: $"{principalKey}:{actionName}",
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = settings.PermitLimit,
                    Window = TimeSpan.FromSeconds(settings.WindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });
    }
});

builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        ApiProblemDetails.Enrich(context.ProblemDetails, context.HttpContext);
    };
});
builder.Services.AddSingleton<ProblemDetailsFactory, RideShareProblemDetailsFactory>();

builder.Services.AddControllers(options =>
{
    options.ModelMetadataDetailsProviders.Add(new QueryParamNameMetadataProvider());
    options.ModelBinderProviders.Insert(0, new ApiDateInputModelBinderProvider());
    options.Filters.Add<FluentValidationActionFilter>();
    options.Filters.Add<RouteBodyIdMatchFilter>();
}).ConfigureApiBehaviorOptions(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var payloadTooLargeProblem = ApiProblemDetails.TryCreateFormSizeLimitProblem(
            context.HttpContext,
            context.ModelState);
        if (payloadTooLargeProblem != null)
        {
            return ApiProblemDetails.ToActionResult(payloadTooLargeProblem);
        }

        var factory = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>();
        var problemDetails = factory.CreateValidationProblemDetails(
            context.HttpContext,
            context.ModelState,
            statusCode: StatusCodes.Status400BadRequest,
            title: "One or more validation errors occurred.");

        return ApiProblemDetails.ToActionResult(problemDetails);
    };
}).AddJsonOptions(options =>
{
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
});
string[] readyHealthTags = ["ready"];
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: readyHealthTags);

var rawOtlpEnv = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
var otlpEndpoint = !string.IsNullOrWhiteSpace(rawOtlpEnv)
    ? rawOtlpEnv.Trim()
    : builder.Configuration["OpenTelemetry:OtlpEndpoint"]?.Trim();

Uri? otlpUri = null;
if (!string.IsNullOrWhiteSpace(otlpEndpoint))
{
    if (!Uri.TryCreate(otlpEndpoint, UriKind.Absolute, out otlpUri)
        || (otlpUri.Scheme != Uri.UriSchemeHttp && otlpUri.Scheme != Uri.UriSchemeHttps))
    {
        throw new InvalidOperationException("OTEL_EXPORTER_OTLP_ENDPOINT must be a valid absolute http/https URI.");
    }
}

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("RideShare.API"))
    .WithTracing(tracing =>
    {
        tracing
            .AddAspNetCoreInstrumentation(options =>
            {
                options.RecordException = true;
                options.Filter = httpContext => !httpContext.Request.Path.StartsWithSegments("/health");
            })
            .AddHttpClientInstrumentation()
            .AddNpgsql();

        if (otlpUri != null)
        {
            tracing.AddOtlpExporter(o => o.Endpoint = otlpUri);
        }
    })
    .WithMetrics(metrics =>
    {
        metrics
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation();

        if (otlpUri != null)
        {
            metrics.AddOtlpExporter(o => o.Endpoint = otlpUri);
        }
    });

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddPolicy("CorsPolicy", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials();
        }
    });
});

builder.Services
    .AddApiVersioning(options =>
    {
        options.ReportApiVersions = true;
        options.AssumeDefaultVersionWhenUnspecified = true;
        options.DefaultApiVersion = new ApiVersion(1, 0);
    })
    .AddMvc()
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    });

builder.Services.AddTransient<IConfigureOptions<SwaggerGenOptions>, ConfigureSwaggerOptions>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    var appSupportedCultures = new[]
    {
        new CultureInfo("et"),
        new CultureInfo("et-EE"),
        new CultureInfo("en-GB"),
        new CultureInfo("en"),
        new CultureInfo("uk"),
        new CultureInfo("uk-UA"),
        new CultureInfo("ru"),
        new CultureInfo("ru-RU")
    };
    options.SupportedCultures = appSupportedCultures;
    options.SupportedUICultures = appSupportedCultures;
    options.DefaultRequestCulture = new RequestCulture("en-GB", "en-GB");
    options.SetDefaultCulture("en-GB");
    options.RequestCultureProviders = new List<IRequestCultureProvider>
    {
        new QueryStringRequestCultureProvider(),
        new CookieRequestCultureProvider(),
        new AcceptLanguageHeaderRequestCultureProvider()
    };
});

var app = builder.Build();

var exportOpenApiIndex = Array.IndexOf(args, "--export-openapi");
if (exportOpenApiIndex >= 0)
{
    var outputPath = exportOpenApiIndex + 1 < args.Length
        ? args[exportOpenApiIndex + 1]
        : throw new ArgumentException("Missing output path after --export-openapi.");

    var swaggerProvider = app.Services.GetRequiredService<ISwaggerProvider>();
    var document = swaggerProvider.GetSwagger("v1");
    var openApiJson = OpenApiExportHelper.SerializeV3(document);

    var fullOutputPath = Path.GetFullPath(outputPath);
    var directory = Path.GetDirectoryName(fullOutputPath);
    if (!string.IsNullOrEmpty(directory))
    {
        Directory.CreateDirectory(directory);
    }

    File.WriteAllText(fullOutputPath, openApiJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    return;
}

var apiVersionDescriptionProvider = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();

if (string.Equals(app.Configuration["AUTO_MIGRATE"], "true", StringComparison.OrdinalIgnoreCase))
{
    using var migrationScope = app.Services.CreateScope();
    var dbContext = migrationScope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (dbContext.Database.IsRelational())
    {
        await dbContext.Database.MigrateAsync();
    }
}

app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();

app.UseSerilogRequestLogging(options =>
{
    options.Logger = app.Services.GetRequiredService<Serilog.ILogger>();
    options.GetLevel = (httpContext, _, ex) =>
    {
        if (ex != null || httpContext.Response.StatusCode >= 500)
        {
            return LogEventLevel.Error;
        }

        if (httpContext.Request.Path.StartsWithSegments("/health"))
        {
            return LogEventLevel.Verbose;
        }

        return LogEventLevel.Information;
    };
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("CorrelationId", httpContext.TraceIdentifier);
        diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value ?? string.Empty);
    };
});

app.UseExceptionHandler(exceptionApp =>
{
    exceptionApp.Run(async context =>
    {
        var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        await ApiProblemDetails.WriteExceptionProblemAsync(
            context,
            exception,
            context.RequestAborted);
    });
});

app.UseStatusCodePages(async statusCodeContext =>
{
    var httpContext = statusCodeContext.HttpContext;
    var problemDetailsService = httpContext.RequestServices.GetService<IProblemDetailsService>();
    var problem = ApiProblemDetails.Create(httpContext, httpContext.Response.StatusCode);

    if (problemDetailsService != null)
    {
        await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem
        });
    }

    if (!httpContext.Response.HasStarted)
    {
        await ApiProblemDetails.WriteProblemAsync(httpContext, problem, httpContext.RequestAborted);
    }
});

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        foreach (var apiVersionDescription in apiVersionDescriptionProvider.ApiVersionDescriptions)
        {
            options.SwaggerEndpoint(
                $"/swagger/{apiVersionDescription.GroupName}/swagger.json",
                apiVersionDescription.GroupName.ToUpperInvariant()
            );
        }
    });
    app.UseMigrationsEndPoint();
}
else
{
    app.UseHsts();
}

if (!string.Equals(app.Configuration["DISABLE_HTTPS_REDIRECTION"], "true", StringComparison.OrdinalIgnoreCase))
{
    app.UseHttpsRedirection();
}
app.UseResponseCompression();
app.UseCors("CorsPolicy");
app.UseLocalFileStorage();
app.UseRouting();

app.UseRequestLocalization(
    app.Services.GetRequiredService<IOptions<RequestLocalizationOptions>>().Value
);

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();
app.MapHub<RidesHub>("/hubs/rides");
app.MapDeepLinksWellKnownEndpoints();
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.Run();

/// <summary>
/// Application entry point exposed for integration testing.
/// </summary>
public partial class Program { }