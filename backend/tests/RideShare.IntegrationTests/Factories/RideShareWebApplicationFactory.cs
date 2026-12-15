using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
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
    private readonly ConcurrentBag<(string AdminConnectionString, string DatabaseName)> _postgresDatabases = [];
    private readonly string _testUploadsPath = Path.Combine(
        Path.GetTempPath(),
        $"rideshare-test-uploads-{Guid.NewGuid():N}");

    protected virtual bool ConfigureDefaultCors => true;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var dbSuffix = Guid.NewGuid().ToString("N")[..12];
        var requestedDbName = builder.GetSetting("test_database_name");
        var inMemoryDbName = requestedDbName ?? $"rideshare_inmem_{dbSuffix}";
        var seedData = !string.Equals(builder.GetSetting("test_seed_data"), "false", StringComparison.OrdinalIgnoreCase);

        builder.UseSetting("JWT:Key", "IntegrationTestSigningKey_NotForProductionUse_32Bytes!");
        builder.UseSetting("JWT:Issuer", "rideshare.ee");
        builder.UseSetting("JWT:AccessTokenExpireMinutes", "15");
        builder.UseSetting("JWT:RefreshTokenExpireDays", "90");
        if (ConfigureDefaultCors)
        {
            builder.UseSetting("Cors:AllowedOrigins:0", "http://localhost:3000");
        }
        builder.UseSetting("RateLimiting:Enabled", "false");
        builder.UseSetting("FileStorage:Provider", "Local");
        builder.UseSetting("FileStorage:LocalPath", _testUploadsPath);
        builder.UseSetting("FileStorage:PublicBaseUrl", "/api/uploads");

        var basePostgresConnection =
            Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION") ??
            Environment.GetEnvironmentVariable("ConnectionStrings__Connection");

        string? postgresTestConnectionString = null;
        if (!string.IsNullOrWhiteSpace(basePostgresConnection))
        {
            var sanitizedSuffix = string.IsNullOrWhiteSpace(requestedDbName)
                ? dbSuffix
                : new string(requestedDbName.Where(char.IsLetterOrDigit).Take(20).ToArray()).ToLowerInvariant();
            var postgresDatabaseName = $"rideshare_test_{sanitizedSuffix}_{Guid.NewGuid().ToString("N")[..6]}";

            var adminBuilder = new NpgsqlConnectionStringBuilder(basePostgresConnection)
            {
                Database = "postgres",
                Pooling = false
            };
            var adminConnectionString = adminBuilder.ConnectionString;

            var testBuilder = new NpgsqlConnectionStringBuilder(basePostgresConnection)
            {
                Database = postgresDatabaseName,
                Pooling = false
            };
            postgresTestConnectionString = testBuilder.ConnectionString;

            CreatePostgresDatabase(adminConnectionString, postgresDatabaseName);
            _postgresDatabases.Add((adminConnectionString, postgresDatabaseName));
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

            // Insert at index 0 so schema migration and test seeding run before
            // application hosted services (e.g. FaqSeedingHostedService).
            services.Insert(
                0,
                ServiceDescriptor.Singleton<IHostedService>(sp =>
                    new TestDatabaseInitializerHostedService(
                        sp.GetRequiredService<IServiceScopeFactory>(),
                        seedData)));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            DropPostgresDatabases();
            CleanupTestUploads();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        DropPostgresDatabases();
        CleanupTestUploads();
        GC.SuppressFinalize(this);
    }

    private void CleanupTestUploads()
    {
        try
        {
            if (Directory.Exists(_testUploadsPath))
            {
                Directory.Delete(_testUploadsPath, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of ephemeral test upload directory
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of ephemeral test upload directory
        }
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

    private void DropPostgresDatabases()
    {
        while (_postgresDatabases.TryTake(out var entry))
        {
            try
            {
                using var conn = new NpgsqlConnection(entry.AdminConnectionString);
                conn.Open();
                using var cmd = conn.CreateCommand();
#pragma warning disable CA2100 // Database name is generated internally from safe alphanumeric characters
                cmd.CommandText = $"DROP DATABASE IF EXISTS \"{entry.DatabaseName}\" WITH (FORCE)";
#pragma warning restore CA2100
                cmd.ExecuteNonQuery();
            }
            catch (NpgsqlException)
            {
                // Best-effort cleanup of ephemeral test database
            }
        }
    }

    private sealed class TestDatabaseInitializerHostedService(
        IServiceScopeFactory scopeFactory,
        bool seedData) : IHostedService
    {
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            if (db.Database.IsRelational())
            {
                await db.Database.MigrateAsync(cancellationToken);
            }
            else
            {
                await db.Database.EnsureCreatedAsync(cancellationToken);
            }

            if (seedData && !await db.Users.AnyAsync(cancellationToken))
            {
                var applicationData = new ApplicationData(db);
                applicationData.InitializeData();
                await db.SaveChangesAsync(cancellationToken);
            }

            db.ChangeTracker.Clear();
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}