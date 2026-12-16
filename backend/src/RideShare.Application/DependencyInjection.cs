using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Application.Common;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;

namespace RideShare.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        services.TryAddSingleton(new ScheduleConflictOptions());
        services.TryAddSingleton(new PendingMatchTimingOptions());
        services.TryAddSingleton(new AppConfigOptions());
        services.TryAddScoped<IRealtimeNotifier, NullRealtimeNotifier>();
        services.TryAddSingleton<IRealtimeSessionRevoker>(NullRealtimeSessionRevoker.Instance);
        services.TryAddScoped<IPushNotificationSender, NullPushNotificationSender>();

        services.TryAddSingleton<ITextSanitizer>(TextSanitizer.Default);
        services.AddScoped<IUserBlockPolicy, UserBlockPolicy>();
        services.AddScoped<IPostCommitDispatcher, PostCommitDispatcher>();

        services.AddScoped<ISessionRevocationService, SessionRevocationService>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountProfileService, AccountProfileService>();
        services.AddScoped<IAccountPrivacyService, AccountPrivacyService>();
        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<IVehicleService, VehicleService>();
        services.AddScoped<ITransportNeedService, TransportNeedService>();
        services.AddScoped<ITransportOfferService, TransportOfferService>();
        services.AddScoped<ITransportAdService, TransportAdService>();
        services.AddScoped<IMatchLifecycleService, MatchLifecycleService>();
        services.AddScoped<IRideMatchingService, RideMatchingService>();
        services.AddScoped<IRideLifecycleService, RideLifecycleService>();
        services.AddScoped<IRideScheduleQueryService, RideScheduleQueryService>();
        services.AddScoped<IRideCompletionService, RideCompletionService>();
        services.AddScoped<IDepartureReminderService, DepartureReminderService>();
        services.AddScoped<ITripShareService, TripShareService>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IDeviceService, DeviceService>();
        services.AddScoped<ISavedAlertService, SavedAlertService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddScoped<IModerationService, ModerationService>();
        services.AddScoped<IFaqService, FaqService>();
        services.AddScoped<IAppConfigService, AppConfigService>();
        services.AddScoped<IUserBlockService, UserBlockService>();
        services.AddScoped<IUserProfileService, UserProfileService>();

        return services;
    }
}