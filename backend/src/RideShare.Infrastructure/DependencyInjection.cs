using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.Common;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using RideShare.Infrastructure.Services;

namespace RideShare.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Connection")));

        services.AddSingleton<NominatimGeocodingCache>();
        services.AddSingleton<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<IIdempotencyMutationState, IdempotencyMutationState>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IAccountDataExportRepository, AccountDataExportRepository>();
        services.AddScoped<IIdentityAdminGateway, IdentityAdminGateway>();
        services.AddScoped<IIdentityAccountGateway, IdentityAccountGateway>();
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<RefreshTokenGraceCache>();
        services.AddSingleton<IRefreshTokenGraceCache>(sp => sp.GetRequiredService<RefreshTokenGraceCache>());
        services.Configure<FrontendOptions>(options =>
        {
            configuration.GetSection(FrontendOptions.SectionName).Bind(options);
            if (string.IsNullOrWhiteSpace(options.BaseUrl))
            {
                options.BaseUrl = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()?.FirstOrDefault();
            }
        });
        services.AddSingleton<IFrontendUrlProvider, FrontendUrlProvider>();

        services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.SectionName));
        var emailProvider = configuration[$"{EmailOptions.SectionName}:Provider"];
        var smtpHost = configuration[$"{EmailOptions.SectionName}:SmtpHost"];
        if (string.Equals(emailProvider, "Smtp", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(smtpHost))
        {
            services.AddScoped<IEmailTransport, SmtpEmailSender>();
        }
        else
        {
            services.AddScoped<IEmailTransport, LoggingEmailSender>();
        }

        services.AddSingleton<QueuedEmailSender>();
        services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<QueuedEmailSender>());
        services.AddSingleton<IPushNotificationSender, LoggingPushNotificationSender>();
        services.AddHostedService<EmailBackgroundService>();
        services.Configure<RideCompletionOptions>(configuration.GetSection(RideCompletionOptions.SectionName));
        services.AddHostedService<RideCompletionBackgroundService>();
        services.Configure<DepartureReminderOptions>(configuration.GetSection(DepartureReminderOptions.SectionName));
        services.AddHostedService<DepartureReminderBackgroundService>();
        services.Configure<IdempotencyCleanupOptions>(configuration.GetSection(IdempotencyCleanupOptions.SectionName));
        services.AddHostedService<IdempotencyCleanupBackgroundService>();
        services.AddHostedService<FaqSeedingHostedService>();

        var scheduleConflictOptions = new ScheduleConflictOptions();
        configuration.GetSection(ScheduleConflictOptions.SectionName).Bind(scheduleConflictOptions);
        services.AddSingleton(scheduleConflictOptions);

        var pendingMatchTimingOptions = new PendingMatchTimingOptions();
        configuration.GetSection(PendingMatchTimingOptions.SectionName).Bind(pendingMatchTimingOptions);
        services.AddSingleton(pendingMatchTimingOptions);

        var nominatimBaseUrl = configuration["Geocoding:BaseUrl"];
        var userAgent = configuration["Geocoding:UserAgent"];

        services.AddHttpClient<IGeocodingService, NominatimGeocodingService>(client =>
        {
            client.BaseAddress = new Uri(
                string.IsNullOrWhiteSpace(nominatimBaseUrl)
                    ? NominatimGeocodingService.DefaultBaseUrl
                    : nominatimBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(4);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                string.IsNullOrWhiteSpace(userAgent)
                    ? NominatimGeocodingService.DefaultUserAgent
                    : userAgent);
        });

        return services;
    }
}