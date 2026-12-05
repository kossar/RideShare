using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
        services.AddScoped<IUnitOfWork, UnitOfWork>();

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