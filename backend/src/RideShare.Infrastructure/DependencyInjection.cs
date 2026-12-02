using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;

namespace RideShare.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Connection")));

        services.AddScoped<IUnitOfWork, UnitOfWork>();

        return services;
    }
}