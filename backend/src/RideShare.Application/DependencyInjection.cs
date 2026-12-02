using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.Services;

namespace RideShare.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<IVehicleService, VehicleService>();
        services.AddScoped<ITransportNeedService, TransportNeedService>();
        services.AddScoped<ITransportOfferService, TransportOfferService>();
        services.AddScoped<ITransportAdService, TransportAdService>();

        return services;
    }
}