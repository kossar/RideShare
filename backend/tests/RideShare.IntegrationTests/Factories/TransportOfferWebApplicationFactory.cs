using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Data;

namespace RideShare.IntegrationTests.Factories;

public class TransportOfferWebApplicationFactory<TStartup> : WebApplicationFactory<TStartup>
    where TStartup : class
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var dbName = builder.GetSetting("test_database_name") ?? Guid.NewGuid().ToString();

        builder.UseSetting("JWT:Key", "IntegrationTestSigningKey_NotForProductionUse_32Bytes!");
        builder.UseSetting("JWT:Issuer", "rideshare.ee");
        builder.UseSetting("JWT:ExpireDays", "7");
        builder.UseSetting("Cors:AllowedOrigins:0", "http://localhost:3000");
        builder.UseSetting("RateLimiting:Enabled", "false");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();

            services.AddDbContext<AppDbContext>(options =>
            {
                options.UseInMemoryDatabase(dbName);
            });

            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            db.Database.EnsureCreated();

            if (db.Users.Any())
            {
                return;
            }

            var applicationData = new ApplicationData(db);
            applicationData.InitializeData();
            db.SaveChanges();
            db.ChangeTracker.Clear();
        });
    }
}