using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Data;

namespace RideShare.IntegrationTests.Factories;

/// <summary>
/// Shared integration test factory for RideShare API.
/// Uses an isolated temporary PostgreSQL database when <c>TEST_POSTGRES_CONNECTION</c> or
/// <c>ConnectionStrings__Connection</c> is configured (e.g. in CI), and falls back to an
/// isolated EF Core InMemory database otherwise.
/// </summary>
public class RideShareWebApplicationFactory : WebApplicationFactory<Program>
{
    private string? _adminConnectionString;
    private string? _postgresDatabaseName;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var dbSuffix = Guid.NewGuid().ToString("N")[..12];
        var requestedDbName = builder.GetSetting("test_database_name");
        var inMemoryDbName = requestedDbName ?? $"rideshare_inmem_{dbSuffix}";
        var seedData = !string.Equals(builder.GetSetting("test_seed_data"), "false", StringComparison.OrdinalIgnoreCase);

        builder.UseSetting("JWT:Key", "IntegrationTestSigningKey_NotForProductionUse_32Bytes!");
        builder.UseSetting("JWT:Issuer", "rideshare.ee");
        builder.UseSetting("JWT:ExpireDays", "7");
        builder.UseSetting("Cors:AllowedOrigins:0", "http://localhost:3000");
        builder.UseSetting("RateLimiting:Enabled", "false");

        var basePostgresConnection =
            Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ??
            Environment.GetEnvironmentVariable("ConnectionStrings__Connection");

        string? postgresTestConnectionString = null;
        if (!string.IsNullOrWhiteSpace(basePostgresConnection))
        {
            var sanitizedSuffix = string.IsNullOrWhiteSpace(requestedDbName)
                ? dbSuffix
                : new string(requestedDbName.Where(char.IsLetterOrDigit).Take(20).ToArray()).ToLowerInvariant();
            _postgresDatabaseName = $"rideshare_test_{sanitizedSuffix}_{Guid.NewGuid().ToString("N")[..6]}";

            var adminBuilder = new NpgsqlConnectionStringBuilder(basePostgresConnection)
            {
                Database = "postgres",
                Pooling = false
            };
            _adminConnectionString = adminBuilder.ConnectionString;

            var testBuilder = new NpgsqlConnectionStringBuilder(basePostgresConnection)
            {
                Database = _postgresDatabaseName,
                Pooling = false
            };
            postgresTestConnectionString = testBuilder.ConnectionString;

            CreatePostgresDatabase(_adminConnectionString, _postgresDatabaseName);
            builder.UseSetting("ConnectionStrings:Connection", postgresTestConnectionString);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();

            if (!string.IsNullOrWhiteSpace(postgresTestConnectionString))
            {
                services.AddDbContext<AppDbContext>(options =>
                {
                    options.UseNpgsql(postgresTestConnectionString);
                });
            }
            else
            {
                services.AddDbContext<AppDbContext>(options =>
                {
                    options.UseInMemoryDatabase(inMemoryDbName);
                });
            }

            var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            db.Database.EnsureCreated();

            if (seedData && !db.Users.Any())
            {
                var applicationData = new ApplicationData(db);
                applicationData.InitializeData();
                db.SaveChanges();
            }

            db.ChangeTracker.Clear();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            DropPostgresDatabase();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        DropPostgresDatabase();
        GC.SuppressFinalize(this);
    }

    private static void CreatePostgresDatabase(string adminConnectionString, string databaseName)
    {
        using var conn = new NpgsqlConnection(adminConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
#pragma warning disable CA2100 // Database name is generated internally from safe alphanumeric characters
        cmd.CommandText = $"CREATE DATABASE \"{databaseName}\"";
#pragma warning restore CA2100
        cmd.ExecuteNonQuery();
    }

    private void DropPostgresDatabase()
    {
        if (string.IsNullOrWhiteSpace(_adminConnectionString) || string.IsNullOrWhiteSpace(_postgresDatabaseName))
        {
            return;
        }

        var adminConn = _adminConnectionString;
        var dbName = _postgresDatabaseName;
        _adminConnectionString = null;
        _postgresDatabaseName = null;

        try
        {
            using var conn = new NpgsqlConnection(adminConn);
            conn.Open();
            using var cmd = conn.CreateCommand();
#pragma warning disable CA2100 // Database name is generated internally from safe alphanumeric characters
            cmd.CommandText = $"DROP DATABASE IF EXISTS \"{dbName}\" WITH (FORCE)";
#pragma warning restore CA2100
            cmd.ExecuteNonQuery();
        }
        catch (NpgsqlException)
        {
            // Best-effort cleanup of ephemeral test database
        }
    }
}