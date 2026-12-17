using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using RideShare.Domain.Entities;
using RideShare.Domain.ValueObjects;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Repositories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class TransportOfferRepositoryTests
{
    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"TransportOfferRepositoryTests_{Guid.NewGuid():N}")
            .Options;
        return new AppDbContext(options);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Fact]
    public async Task RemoveStopLocations_SoftDeletesTrackedAndDetachedStops_AndRemovesAddedStops()
    {
        var fixedNow = new DateTimeOffset(2026, 6, 15, 10, 30, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedNow);
        var offerId = Guid.NewGuid();
        var trackedStopId = Guid.NewGuid();
        var detachedStopId = Guid.NewGuid();
        var addedStopId = Guid.NewGuid();

        await using var db = CreateDbContext();
        db.TransportOfferStops.AddRange(
            new TransportOfferStop
            {
                Id = trackedStopId,
                TransportOfferId = offerId,
                OrderIndex = 0,
                City = "Kose",
                Coordinates = GeoPoint.FromNullable(59.1886, 25.1689)
            },
            new TransportOfferStop
            {
                Id = detachedStopId,
                TransportOfferId = offerId,
                OrderIndex = 1,
                City = "Paide",
                Coordinates = GeoPoint.FromNullable(58.8856, 25.5572)
            });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var trackedStop = await db.TransportOfferStops.FirstAsync(s => s.Id == trackedStopId);
        var detachedStop = await db.TransportOfferStops.AsNoTracking().FirstAsync(s => s.Id == detachedStopId);
        var addedStop = new TransportOfferStop
        {
            Id = addedStopId,
            TransportOfferId = offerId,
            OrderIndex = 2,
            City = "Põltsamaa",
            Coordinates = GeoPoint.FromNullable(58.6525, 25.9706)
        };
        db.TransportOfferStops.Add(addedStop);

        var repository = new TransportOfferRepository(db, timeProvider);
        repository.RemoveStopLocations([trackedStop, detachedStop, addedStop]);

        db.Entry(trackedStop).State.Should().Be(EntityState.Modified);
        db.Entry(detachedStop).State.Should().Be(EntityState.Modified);
        db.Entry(addedStop).State.Should().Be(EntityState.Detached);

        await db.SaveChangesAsync();

        var persisted = await db.TransportOfferStops.AsNoTracking()
            .Where(s => s.TransportOfferId == offerId)
            .ToDictionaryAsync(s => s.Id);

        persisted.Should().HaveCount(2);
        persisted.Should().NotContainKey(addedStopId);

        persisted[trackedStopId].IsDeleted.Should().BeTrue();
        persisted[trackedStopId].DeletedAt.Should().Be(fixedNow.UtcDateTime);
        persisted[trackedStopId].Coordinates.Should().NotBeNull();
        persisted[trackedStopId].Coordinates!.Latitude.Should().Be(59.1886);

        persisted[detachedStopId].IsDeleted.Should().BeTrue();
        persisted[detachedStopId].DeletedAt.Should().Be(fixedNow.UtcDateTime);
        persisted[detachedStopId].Coordinates.Should().NotBeNull();
        persisted[detachedStopId].Coordinates!.Latitude.Should().Be(58.8856);
    }
}