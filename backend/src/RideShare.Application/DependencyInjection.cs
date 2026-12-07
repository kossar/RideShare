using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.Services;

namespace RideShare.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<IVehicleService, VehicleService>();
        services.AddScoped<ITransportNeedService, TransportNeedService>();
        services.AddScoped<ITransportOfferService, TransportOfferService>();
        services.AddScoped<ITransportAdService, TransportAdService>();
        services.AddScoped<ITransportService, TransportService>();
        services.AddScoped<IRideCompletionService, RideCompletionService>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<ISavedAlertService, SavedAlertService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddScoped<IModerationService, ModerationService>();
        services.AddScoped<IFaqService, FaqService>();
        services.AddScoped<IUserBlockService, UserBlockService>();

        return services;
    }
}