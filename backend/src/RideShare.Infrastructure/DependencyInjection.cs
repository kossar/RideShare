using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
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

        services.AddHttpContextAccessor();
        services.AddOptions<FileStorageOptions>()
            .Bind(configuration.GetSection(FileStorageOptions.SectionName));
        var fileStorageProvider = configuration[$"{FileStorageOptions.SectionName}:Provider"];
        if (string.IsNullOrWhiteSpace(fileStorageProvider)
            || string.Equals(fileStorageProvider.Trim(), FileStorageOptions.LocalProvider, StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IFileStorageService, LocalFileStorageService>();
        }
        else
        {
            throw new InvalidOperationException(
                $"Unsupported FileStorage:Provider '{fileStorageProvider}'. Supported providers: {FileStorageOptions.LocalProvider}.");
        }

        services.AddSingleton<IAvatarImageProcessor, SkiaAvatarImageProcessor>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<PushNotificationsOptions>()
            .Bind(configuration.GetSection(PushNotificationsOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PushNotificationsOptions>, PushNotificationsOptionsValidator>();

        services.AddSingleton<QueuedPushNotificationSender>();
        services.AddSingleton<IPushNotificationSender>(sp => sp.GetRequiredService<QueuedPushNotificationSender>());

        var pushProvider = configuration[$"{PushNotificationsOptions.SectionName}:Provider"];
        if (string.Equals(pushProvider?.Trim(), PushNotificationsOptions.FcmProvider, StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<FcmAccessTokenProvider>();
            services.AddHttpClient<IPushNotificationTransport, FcmPushNotificationSender>((sp, client) =>
            {
                var opts = sp.GetRequiredService<IOptions<PushNotificationsOptions>>().Value;
                client.Timeout = opts.Fcm.RequestTimeout > TimeSpan.Zero
                    ? opts.Fcm.RequestTimeout
                    : TimeSpan.FromSeconds(10);
            });
        }
        else
        {
            services.AddSingleton<IPushNotificationTransport, LoggingPushNotificationSender>();
        }

        services.AddHostedService<EmailBackgroundService>();
        services.AddHostedService<PushNotificationBackgroundService>();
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

        var appConfigOptions = new AppConfigOptions();
        configuration.GetSection(AppConfigOptions.SectionName).Bind(appConfigOptions);
        services.AddSingleton(appConfigOptions);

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