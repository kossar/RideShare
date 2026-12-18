using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Location;
using RideShare.Application.Helpers;
using RideShare.Domain.Entities;
using RideShare.Domain.Identity;
using RideShare.Domain.ValueObjects;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class LocationCoordinatesLockReloadTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public LocationCoordinatesLockReloadTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private bool IsPostgres()
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.IsNpgsql();
    }

    private async Task<Guid> SeedUserAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = $"loc_lock_{Guid.NewGuid():N}@test.com",
            NormalizedUserName = $"LOC_LOCK_{Guid.NewGuid():N}@TEST.COM",
            Email = $"loc_lock_{Guid.NewGuid():N}@test.com",
            NormalizedEmail = $"LOC_LOCK_{Guid.NewGuid():N}@TEST.COM",
            EmailConfirmed = true,
            FirstName = "Lock",
            LastName = "Tester",
            SecurityStamp = Guid.NewGuid().ToString()
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task LocationRepository_LockForUpdateAsync_ReloadsOwnedCoordinates_AcrossNullAndNonNullTransitions()
    {
        var userId = await SeedUserAsync();
        var locationId = Guid.NewGuid();

        using (var seedScope = _factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            seedDb.Location.Add(new Location
            {
                Id = locationId,
                UserId = userId,
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1",
                Coordinates = null
            });
            await seedDb.SaveChangesAsync();
        }

        if (!IsPostgres())
        {
            using var inMemScope = _factory.Services.CreateScope();
            var inMemDb = inMemScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var inMemRepo = new LocationRepository(inMemDb);
            var tracked = await inMemRepo.GetByIdForUpdateAsync(locationId, userId);
            tracked.Should().NotBeNull();
            await inMemRepo.LockForUpdateAsync(tracked!);
            tracked!.Coordinates.Should().BeNull();
            return;
        }

        // Transition 1: null -> non-null
        using (var scope1 = _factory.Services.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo1 = new LocationRepository(db1);
            var tracked = await repo1.GetByIdForUpdateAsync(locationId, userId);
            tracked.Should().NotBeNull();
            tracked!.Coordinates.Should().BeNull();

            using (var scope2 = _factory.Services.CreateScope())
            {
                var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
                var concurrent = await db2.Location.SingleAsync(l => l.Id == locationId);
                concurrent.Coordinates = GeoPoint.Create(59.4370, 24.7536);
                await db2.SaveChangesAsync();
            }

            await using var tx = await db1.Database.BeginTransactionAsync();
            await repo1.LockForUpdateAsync(tracked);
            await tx.CommitAsync();

            tracked.Coordinates.Should().Be(GeoPoint.Create(59.4370, 24.7536));
            db1.Entry(tracked).State.Should().Be(EntityState.Unchanged);
            db1.ChangeTracker.HasChanges().Should().BeFalse();
        }

        // Transition 2: non-null -> non-null (different coordinates)
        using (var scope1 = _factory.Services.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo1 = new LocationRepository(db1);
            var tracked = await repo1.GetByIdForUpdateAsync(locationId, userId);
            tracked.Should().NotBeNull();
            tracked!.Coordinates.Should().Be(GeoPoint.Create(59.4370, 24.7536));

            using (var scope2 = _factory.Services.CreateScope())
            {
                var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
                var concurrent = await db2.Location.SingleAsync(l => l.Id == locationId);
                concurrent.Coordinates = GeoPoint.Create(58.3776, 26.7290);
                await db2.SaveChangesAsync();
            }

            await using var tx = await db1.Database.BeginTransactionAsync();
            await repo1.LockForUpdateAsync(tracked);
            await tx.CommitAsync();

            tracked.Coordinates.Should().Be(GeoPoint.Create(58.3776, 26.7290));
            db1.Entry(tracked).State.Should().Be(EntityState.Unchanged);
            db1.ChangeTracker.HasChanges().Should().BeFalse();

            // Verify EntityComparisonHelper and snapshot creation observe the refreshed post-lock coordinates.
            var incomingMatchingPreLock = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru 1",
                Latitude = 59.4370,
                Longitude = 24.7536
            };
            EntityComparisonHelper.HasLocationChanged(tracked, incomingMatchingPreLock).Should().BeTrue();
            var snapshot = tracked.CreateSnapshotCopyForUser(userId);
            snapshot.Coordinates.Should().Be(GeoPoint.Create(58.3776, 26.7290));
        }

        // Transition 3: non-null -> null, followed by null -> null and post-reload non-null mutation
        using (var scope1 = _factory.Services.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo1 = new LocationRepository(db1);
            var tracked = await repo1.GetByIdForUpdateAsync(locationId, userId);
            tracked.Should().NotBeNull();
            tracked!.Coordinates.Should().Be(GeoPoint.Create(58.3776, 26.7290));

            using (var scope2 = _factory.Services.CreateScope())
            {
                var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
                var concurrent = await db2.Location.SingleAsync(l => l.Id == locationId);
                concurrent.Coordinates = null;
                await db2.SaveChangesAsync();
            }

            await using (var tx = await db1.Database.BeginTransactionAsync())
            {
                await repo1.LockForUpdateAsync(tracked);
                tracked.Coordinates.Should().BeNull();
                db1.Entry(tracked).State.Should().Be(EntityState.Unchanged);
                db1.ChangeTracker.HasChanges().Should().BeFalse();

                // Transition 4: null -> null remains clean
                await repo1.LockForUpdateAsync(tracked);
                tracked.Coordinates.Should().BeNull();
                db1.ChangeTracker.HasChanges().Should().BeFalse();

                // Post-reload mutation (null -> non-null) persists properly
                tracked.Coordinates = GeoPoint.Create(58.3859, 24.4971);
                await db1.SaveChangesAsync();
                await tx.CommitAsync();
            }
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persisted = await verifyDb.Location.AsNoTracking().SingleAsync(l => l.Id == locationId);
            persisted.Coordinates.Should().Be(GeoPoint.Create(58.3859, 24.4971));
        }

        // Post-reload mutation (non-null -> null) persists properly after concurrent non-null -> non-null reload
        using (var scope1 = _factory.Services.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo1 = new LocationRepository(db1);
            var tracked = await repo1.GetByIdForUpdateAsync(locationId, userId);
            tracked.Should().NotBeNull();

            using (var scope2 = _factory.Services.CreateScope())
            {
                var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
                var concurrent = await db2.Location.SingleAsync(l => l.Id == locationId);
                concurrent.Coordinates = GeoPoint.Create(59.1000, 24.1000);
                await db2.SaveChangesAsync();
            }

            await using var tx = await db1.Database.BeginTransactionAsync();
            await repo1.LockForUpdateAsync(tracked!);
            tracked!.Coordinates.Should().Be(GeoPoint.Create(59.1000, 24.1000));

            tracked.Coordinates = null;
            await db1.SaveChangesAsync();
            await tx.CommitAsync();
        }

        using (var verifyScope = _factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var persisted = await verifyDb.Location.AsNoTracking().SingleAsync(l => l.Id == locationId);
            persisted.Coordinates.Should().BeNull();
        }
    }

    [Fact]
    public async Task TransportOfferRepository_LockForUpdateAsync_ReloadsLocationCoordinates_OnInPlaceEditAndFkReassignment()
    {
        var userId = await SeedUserAsync();
        var startLocId = Guid.NewGuid();
        var destLocId = Guid.NewGuid();
        var reassignedLocId = Guid.NewGuid();
        var vehicleId = Guid.NewGuid();
        var offerId = Guid.NewGuid();

        using (var seedScope = _factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            seedDb.Location.AddRange(
                new Location
                {
                    Id = startLocId,
                    UserId = userId,
                    Country = "Estonia",
                    City = "Tallinn",
                    Address = "Viru 1",
                    Coordinates = null
                },
                new Location
                {
                    Id = destLocId,
                    UserId = userId,
                    Country = "Estonia",
                    City = "Tartu",
                    Address = "Riia 2",
                    Coordinates = GeoPoint.Create(58.3776, 26.7290)
                },
                new Location
                {
                    Id = reassignedLocId,
                    UserId = userId,
                    Country = "Estonia",
                    City = "Valga",
                    Address = "Kesk 5",
                    Coordinates = GeoPoint.Create(57.7700, 26.0400)
                });
            seedDb.Vehicle.Add(new Vehicle
            {
                Id = vehicleId,
                UserId = userId,
                Make = "Skoda",
                Model = "Octavia",
                Number = "506AAA"
            });
            seedDb.TransportOffer.Add(new TransportOffer
            {
                Id = offerId,
                UserId = userId,
                StartLocationId = startLocId,
                DestinationLocationId = destLocId,
                VehicleId = vehicleId,
                AvailableSeatCount = 3,
                Price = 15m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(2)
            });
            await seedDb.SaveChangesAsync();
        }

        if (!IsPostgres())
        {
            using var inMemScope = _factory.Services.CreateScope();
            var inMemDb = inMemScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var inMemRepo = new TransportOfferRepository(inMemDb);
            var tracked = await inMemRepo.GetByIdForUpdateAsync(offerId, userId);
            tracked.Should().NotBeNull();
            await inMemRepo.LockForUpdateAsync(tracked!);
            return;
        }

        // Case 1: In-place concurrent updates to StartLocation (null -> non-null) and DestinationLocation (non-null -> null)
        using (var scope1 = _factory.Services.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo1 = new TransportOfferRepository(db1);
            var offer = await repo1.GetByIdForUpdateAsync(offerId, userId);
            offer.Should().NotBeNull();
            offer!.StartLocation!.Coordinates.Should().BeNull();
            offer.DestinationLocation!.Coordinates.Should().Be(GeoPoint.Create(58.3776, 26.7290));

            using (var scope2 = _factory.Services.CreateScope())
            {
                var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
                var s = await db2.Location.SingleAsync(l => l.Id == startLocId);
                var d = await db2.Location.SingleAsync(l => l.Id == destLocId);
                s.Coordinates = GeoPoint.Create(59.4370, 24.7536);
                d.Coordinates = null;
                await db2.SaveChangesAsync();
            }

            await using var tx = await db1.Database.BeginTransactionAsync();
            await repo1.LockForUpdateAsync(offer);
            await tx.CommitAsync();

            offer.StartLocation!.Coordinates.Should().Be(GeoPoint.Create(59.4370, 24.7536));
            offer.DestinationLocation!.Coordinates.Should().BeNull();
            db1.ChangeTracker.HasChanges().Should().BeFalse();
        }

        // Case 2: FK reassignment to another Location that is already tracked in DbContext with stale Coordinates
        using (var scope1 = _factory.Services.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo1 = new TransportOfferRepository(db1);
            var offer = await repo1.GetByIdForUpdateAsync(offerId, userId);
            var preTrackedReassigned = await db1.Location.SingleAsync(l => l.Id == reassignedLocId);
            preTrackedReassigned.Coordinates.Should().Be(GeoPoint.Create(57.7700, 26.0400));

            using (var scope2 = _factory.Services.CreateScope())
            {
                var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
                var reassigned = await db2.Location.SingleAsync(l => l.Id == reassignedLocId);
                reassigned.Coordinates = GeoPoint.Create(57.7778, 26.0473);
                var concurrentOffer = await db2.TransportOffer.SingleAsync(o => o.Id == offerId);
                concurrentOffer.StartLocationId = reassignedLocId;
                await db2.SaveChangesAsync();
            }

            await using var tx = await db1.Database.BeginTransactionAsync();
            await repo1.LockForUpdateAsync(offer!);
            await tx.CommitAsync();

            offer!.StartLocationId.Should().Be(reassignedLocId);
            offer.StartLocation!.Coordinates.Should().Be(GeoPoint.Create(57.7778, 26.0473));
            db1.ChangeTracker.HasChanges().Should().BeFalse();
        }
    }

    [Fact]
    public async Task TransportNeedRepository_LockForUpdateAsync_ReloadsLocationCoordinates_OnInPlaceEditAndFkReassignment()
    {
        var userId = await SeedUserAsync();
        var startLocId = Guid.NewGuid();
        var destLocId = Guid.NewGuid();
        var reassignedLocId = Guid.NewGuid();
        var needId = Guid.NewGuid();

        using (var seedScope = _factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            seedDb.Location.AddRange(
                new Location
                {
                    Id = startLocId,
                    UserId = userId,
                    Country = "Estonia",
                    City = "Tallinn",
                    Address = "Viru 1",
                    Coordinates = GeoPoint.Create(59.4370, 24.7536)
                },
                new Location
                {
                    Id = destLocId,
                    UserId = userId,
                    Country = "Estonia",
                    City = "Parnu",
                    Address = "Ranna 1",
                    Coordinates = null
                },
                new Location
                {
                    Id = reassignedLocId,
                    UserId = userId,
                    Country = "Estonia",
                    City = "Narva",
                    Address = "Peetri 1",
                    Coordinates = GeoPoint.Create(59.3772, 28.1903)
                });
            seedDb.TransportNeed.Add(new TransportNeed
            {
                Id = needId,
                UserId = userId,
                StartLocationId = startLocId,
                DestinationLocationId = destLocId,
                PersonCount = 2,
                Price = 12m,
                IsAd = true,
                StartAt = DateTime.UtcNow.AddDays(2)
            });
            await seedDb.SaveChangesAsync();
        }

        if (!IsPostgres())
        {
            using var inMemScope = _factory.Services.CreateScope();
            var inMemDb = inMemScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var inMemRepo = new TransportNeedRepository(inMemDb);
            var tracked = await inMemRepo.GetByIdForUpdateAsync(needId, userId);
            tracked.Should().NotBeNull();
            await inMemRepo.LockForUpdateAsync(tracked!);
            return;
        }

        // Case 1: In-place concurrent updates to StartLocation (non-null -> null) and DestinationLocation (null -> non-null)
        using (var scope1 = _factory.Services.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo1 = new TransportNeedRepository(db1);
            var need = await repo1.GetByIdForUpdateAsync(needId, userId);
            need.Should().NotBeNull();
            need!.StartLocation!.Coordinates.Should().Be(GeoPoint.Create(59.4370, 24.7536));
            need.DestinationLocation!.Coordinates.Should().BeNull();

            using (var scope2 = _factory.Services.CreateScope())
            {
                var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
                var s = await db2.Location.SingleAsync(l => l.Id == startLocId);
                var d = await db2.Location.SingleAsync(l => l.Id == destLocId);
                s.Coordinates = null;
                d.Coordinates = GeoPoint.Create(58.3859, 24.4971);
                await db2.SaveChangesAsync();
            }

            await using var tx = await db1.Database.BeginTransactionAsync();
            await repo1.LockForUpdateAsync(need);
            await tx.CommitAsync();

            need.StartLocation!.Coordinates.Should().BeNull();
            need.DestinationLocation!.Coordinates.Should().Be(GeoPoint.Create(58.3859, 24.4971));
            db1.ChangeTracker.HasChanges().Should().BeFalse();
        }

        // Case 2: FK reassignment to another Location that is already tracked in DbContext with stale Coordinates
        using (var scope1 = _factory.Services.CreateScope())
        {
            var db1 = scope1.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo1 = new TransportNeedRepository(db1);
            var need = await repo1.GetByIdForUpdateAsync(needId, userId);
            var preTrackedReassigned = await db1.Location.SingleAsync(l => l.Id == reassignedLocId);
            preTrackedReassigned.Coordinates.Should().Be(GeoPoint.Create(59.3772, 28.1903));

            using (var scope2 = _factory.Services.CreateScope())
            {
                var db2 = scope2.ServiceProvider.GetRequiredService<AppDbContext>();
                var reassigned = await db2.Location.SingleAsync(l => l.Id == reassignedLocId);
                reassigned.Coordinates = GeoPoint.Create(59.3797, 28.1791);
                var concurrentNeed = await db2.TransportNeed.SingleAsync(n => n.Id == needId);
                concurrentNeed.DestinationLocationId = reassignedLocId;
                await db2.SaveChangesAsync();
            }

            await using var tx = await db1.Database.BeginTransactionAsync();
            await repo1.LockForUpdateAsync(need!);
            await tx.CommitAsync();

            need!.DestinationLocationId.Should().Be(reassignedLocId);
            need.DestinationLocation!.Coordinates.Should().Be(GeoPoint.Create(59.3797, 28.1791));
            db1.ChangeTracker.HasChanges().Should().BeFalse();
        }
    }
}