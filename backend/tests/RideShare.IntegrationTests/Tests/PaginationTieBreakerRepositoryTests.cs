using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Ad;
using RideShare.Domain.Entities;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class PaginationTieBreakerRepositoryTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 6, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTime SharedCreatedAt = new(2026, 6, 15, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SharedFutureStartAt = new(2026, 6, 20, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SharedPastStartAt = new(2026, 6, 10, 12, 0, 0, DateTimeKind.Utc);

    // Deliberately non-monotonic insertion order so deterministic Id descending order
    // (Id4, Id3, Id2, Id1) cannot match insertion order.
    private static readonly Guid Id1 = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Id2 = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Id3 = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid Id4 = Guid.Parse("00000000-0000-0000-0000-000000000004");
    private static readonly Guid[] ScrambledIds = [Id3, Id1, Id4, Id2];
    private static readonly Guid[] ExpectedPage1Ids = [Id4, Id3];
    private static readonly Guid[] ExpectedPage2Ids = [Id2, Id1];

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"PaginationTieBreakerTests_{Guid.NewGuid():N}")
            .Options;
        return new AppDbContext(options);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private static async Task<(User User, Location StartLocation, Location DestLocation, Vehicle Vehicle)> SeedBaseFixturesAsync(AppDbContext db)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = "driver@example.com",
            Email = "driver@example.com",
            FirstName = "Driver",
            LastName = "Tester",
            EmailConfirmed = true
        };

        var startLocation = new Location
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1",
            IsSnapshot = true
        };

        var destLocation = new Location
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Country = "Estonia",
            City = "Tartu",
            Address = "Raekoja 1",
            IsSnapshot = true
        };

        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Make = "Toyota",
            Model = "Corolla",
            Color = "Blue",
            DefaultSeatCount = 4,
            Number = "123ABC",
            IsSnapshot = true
        };

        db.Users.Add(user);
        db.Location.AddRange(startLocation, destLocation);
        db.Vehicle.Add(vehicle);
        await db.SaveChangesAsync();

        return (user, startLocation, destLocation, vehicle);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("startAtAsc")]
    [InlineData("priceAsc")]
    [InlineData("priceDesc")]
    public async Task TransportOfferRepository_GetPagedActiveAdsAsync_UsesDeterministicIdTieBreaker(string? sortBy)
    {
        await using var db = CreateDbContext();
        var (user, startLocation, destLocation, vehicle) = await SeedBaseFixturesAsync(db);

        var offers = ScrambledIds.Select(id => new TransportOffer
        {
            Id = id,
            UserId = user.Id,
            StartLocationId = startLocation.Id,
            DestinationLocationId = destLocation.Id,
            VehicleId = vehicle.Id,
            AvailableSeatCount = 3,
            Price = 15m,
            IsAd = true,
            StartAt = SharedFutureStartAt
        }).ToList();

        db.TransportOffer.AddRange(offers);
        await db.SaveChangesAsync();

        foreach (var offer in offers)
        {
            offer.CreatedAt = SharedCreatedAt;
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new TransportOfferRepository(db, new FixedTimeProvider(FixedNow));
        var filter = new AdFilterParams { SortBy = sortBy };

        var page1 = await repository.GetPagedActiveAdsAsync(null, null, page: 1, pageSize: 2, filter);
        var page2 = await repository.GetPagedActiveAdsAsync(null, null, page: 2, pageSize: 2, filter);

        page1.TotalCount.Should().Be(4);
        page2.TotalCount.Should().Be(4);
        page1.Items.Select(x => x.Id).Should().Equal(ExpectedPage1Ids);
        page2.Items.Select(x => x.Id).Should().Equal(ExpectedPage2Ids);
        page1.Items.Select(x => x.Id).Intersect(page2.Items.Select(x => x.Id)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("past", false)]
    [InlineData("all", true)]
    public async Task TransportOfferRepository_GetPagedUserAdsAsync_UsesDeterministicIdTieBreaker(string? status, bool isFuture)
    {
        await using var db = CreateDbContext();
        var (user, startLocation, destLocation, vehicle) = await SeedBaseFixturesAsync(db);
        var startAt = isFuture ? SharedFutureStartAt : SharedPastStartAt;

        var offers = ScrambledIds.Select(id => new TransportOffer
        {
            Id = id,
            UserId = user.Id,
            StartLocationId = startLocation.Id,
            DestinationLocationId = destLocation.Id,
            VehicleId = vehicle.Id,
            AvailableSeatCount = 3,
            Price = 15m,
            IsAd = true,
            StartAt = startAt
        }).ToList();

        db.TransportOffer.AddRange(offers);
        await db.SaveChangesAsync();

        foreach (var offer in offers)
        {
            offer.CreatedAt = SharedCreatedAt;
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new TransportOfferRepository(db, new FixedTimeProvider(FixedNow));

        var page1 = await repository.GetPagedUserAdsAsync(user.Id, page: 1, pageSize: 2, status);
        var page2 = await repository.GetPagedUserAdsAsync(user.Id, page: 2, pageSize: 2, status);

        page1.TotalCount.Should().Be(4);
        page2.TotalCount.Should().Be(4);
        page1.Items.Select(x => x.Id).Should().Equal(ExpectedPage1Ids);
        page2.Items.Select(x => x.Id).Should().Equal(ExpectedPage2Ids);
        page1.Items.Select(x => x.Id).Intersect(page2.Items.Select(x => x.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task TransportOfferRepository_GetLatestActiveAdsAsync_UsesDeterministicIdTieBreaker()
    {
        await using var db = CreateDbContext();
        var (user, startLocation, destLocation, vehicle) = await SeedBaseFixturesAsync(db);

        var offers = ScrambledIds.Select(id => new TransportOffer
        {
            Id = id,
            UserId = user.Id,
            StartLocationId = startLocation.Id,
            DestinationLocationId = destLocation.Id,
            VehicleId = vehicle.Id,
            AvailableSeatCount = 3,
            Price = 15m,
            IsAd = true,
            StartAt = SharedFutureStartAt
        }).ToList();

        db.TransportOffer.AddRange(offers);
        await db.SaveChangesAsync();

        foreach (var offer in offers)
        {
            offer.CreatedAt = SharedCreatedAt;
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new TransportOfferRepository(db, new FixedTimeProvider(FixedNow));

        var latest = await repository.GetLatestActiveAdsAsync(count: 2, viewerUserId: null);

        latest.Select(x => x.Id).Should().Equal(ExpectedPage1Ids);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("startAtAsc")]
    [InlineData("priceAsc")]
    [InlineData("priceDesc")]
    public async Task TransportNeedRepository_GetPagedActiveAdsAsync_UsesDeterministicIdTieBreaker(string? sortBy)
    {
        await using var db = CreateDbContext();
        var (user, startLocation, destLocation, _) = await SeedBaseFixturesAsync(db);

        var needs = ScrambledIds.Select(id => new TransportNeed
        {
            Id = id,
            UserId = user.Id,
            StartLocationId = startLocation.Id,
            DestinationLocationId = destLocation.Id,
            PersonCount = 2,
            Price = 12m,
            IsAd = true,
            StartAt = SharedFutureStartAt
        }).ToList();

        db.TransportNeed.AddRange(needs);
        await db.SaveChangesAsync();

        foreach (var need in needs)
        {
            need.CreatedAt = SharedCreatedAt;
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new TransportNeedRepository(db, new FixedTimeProvider(FixedNow));
        var filter = new AdFilterParams { SortBy = sortBy };

        var page1 = await repository.GetPagedActiveAdsAsync(null, null, page: 1, pageSize: 2, filter);
        var page2 = await repository.GetPagedActiveAdsAsync(null, null, page: 2, pageSize: 2, filter);

        page1.TotalCount.Should().Be(4);
        page2.TotalCount.Should().Be(4);
        page1.Items.Select(x => x.Id).Should().Equal(ExpectedPage1Ids);
        page2.Items.Select(x => x.Id).Should().Equal(ExpectedPage2Ids);
        page1.Items.Select(x => x.Id).Intersect(page2.Items.Select(x => x.Id)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("past", false)]
    [InlineData("all", true)]
    public async Task TransportNeedRepository_GetPagedUserAdsAsync_UsesDeterministicIdTieBreaker(string? status, bool isFuture)
    {
        await using var db = CreateDbContext();
        var (user, startLocation, destLocation, _) = await SeedBaseFixturesAsync(db);
        var startAt = isFuture ? SharedFutureStartAt : SharedPastStartAt;

        var needs = ScrambledIds.Select(id => new TransportNeed
        {
            Id = id,
            UserId = user.Id,
            StartLocationId = startLocation.Id,
            DestinationLocationId = destLocation.Id,
            PersonCount = 2,
            Price = 12m,
            IsAd = true,
            StartAt = startAt
        }).ToList();

        db.TransportNeed.AddRange(needs);
        await db.SaveChangesAsync();

        foreach (var need in needs)
        {
            need.CreatedAt = SharedCreatedAt;
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new TransportNeedRepository(db, new FixedTimeProvider(FixedNow));

        var page1 = await repository.GetPagedUserAdsAsync(user.Id, page: 1, pageSize: 2, status);
        var page2 = await repository.GetPagedUserAdsAsync(user.Id, page: 2, pageSize: 2, status);

        page1.TotalCount.Should().Be(4);
        page2.TotalCount.Should().Be(4);
        page1.Items.Select(x => x.Id).Should().Equal(ExpectedPage1Ids);
        page2.Items.Select(x => x.Id).Should().Equal(ExpectedPage2Ids);
        page1.Items.Select(x => x.Id).Intersect(page2.Items.Select(x => x.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task TransportNeedRepository_GetLatestActiveAdsAsync_UsesDeterministicIdTieBreaker()
    {
        await using var db = CreateDbContext();
        var (user, startLocation, destLocation, _) = await SeedBaseFixturesAsync(db);

        var needs = ScrambledIds.Select(id => new TransportNeed
        {
            Id = id,
            UserId = user.Id,
            StartLocationId = startLocation.Id,
            DestinationLocationId = destLocation.Id,
            PersonCount = 2,
            Price = 12m,
            IsAd = true,
            StartAt = SharedFutureStartAt
        }).ToList();

        db.TransportNeed.AddRange(needs);
        await db.SaveChangesAsync();

        foreach (var need in needs)
        {
            need.CreatedAt = SharedCreatedAt;
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new TransportNeedRepository(db, new FixedTimeProvider(FixedNow));

        var latest = await repository.GetLatestActiveAdsAsync(count: 2, viewerUserId: null);

        latest.Select(x => x.Id).Should().Equal(ExpectedPage1Ids);
    }

    [Fact]
    public async Task LocationRepository_GetPagedByUserAsync_UsesDeterministicIdTieBreaker()
    {
        await using var db = CreateDbContext();
        var userId = Guid.NewGuid();

        var locations = ScrambledIds.Select((id, index) => new Location
        {
            Id = id,
            UserId = userId,
            Country = "Estonia",
            City = $"City {index}",
            Address = $"Street {index}",
            IsSnapshot = false
        }).ToList();

        db.Location.AddRange(locations);
        await db.SaveChangesAsync();

        foreach (var location in locations)
        {
            location.CreatedAt = SharedCreatedAt;
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new LocationRepository(db);

        var page1 = await repository.GetPagedByUserAsync(userId, page: 1, pageSize: 2);
        var page2 = await repository.GetPagedByUserAsync(userId, page: 2, pageSize: 2);

        page1.TotalCount.Should().Be(4);
        page2.TotalCount.Should().Be(4);
        page1.Items.Select(x => x.Id).Should().Equal(ExpectedPage1Ids);
        page2.Items.Select(x => x.Id).Should().Equal(ExpectedPage2Ids);
        page1.Items.Select(x => x.Id).Intersect(page2.Items.Select(x => x.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task VehicleRepository_GetPagedByUserAsync_UsesDeterministicIdTieBreaker()
    {
        await using var db = CreateDbContext();
        var userId = Guid.NewGuid();

        var vehicles = ScrambledIds.Select((id, index) => new Vehicle
        {
            Id = id,
            UserId = userId,
            Make = "Toyota",
            Model = $"Model {index}",
            Color = "Silver",
            DefaultSeatCount = 4,
            Number = $"10{index}ABC",
            IsSnapshot = false
        }).ToList();

        db.Vehicle.AddRange(vehicles);
        await db.SaveChangesAsync();

        foreach (var vehicle in vehicles)
        {
            vehicle.CreatedAt = SharedCreatedAt;
        }
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var repository = new VehicleRepository(db);

        var page1 = await repository.GetPagedByUserAsync(userId, page: 1, pageSize: 2);
        var page2 = await repository.GetPagedByUserAsync(userId, page: 2, pageSize: 2);

        page1.TotalCount.Should().Be(4);
        page2.TotalCount.Should().Be(4);
        page1.Items.Select(x => x.Id).Should().Equal(ExpectedPage1Ids);
        page2.Items.Select(x => x.Id).Should().Equal(ExpectedPage2Ids);
        page1.Items.Select(x => x.Id).Intersect(page2.Items.Select(x => x.Id)).Should().BeEmpty();
    }
}