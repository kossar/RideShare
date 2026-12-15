using FluentAssertions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.Helpers;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Repositories;
using Xunit;

namespace RideShare.UnitTests;

public class DepartureTimeWindowTests
{
    [Theory]
    [InlineData(0, 0, 0, EDepartureTimeWindow.Night)]
    [InlineData(5, 59, 0, EDepartureTimeWindow.Night)]
    [InlineData(6, 0, 0, EDepartureTimeWindow.Morning)]
    [InlineData(11, 59, 0, EDepartureTimeWindow.Morning)]
    [InlineData(12, 0, 0, EDepartureTimeWindow.Afternoon)]
    [InlineData(17, 59, 0, EDepartureTimeWindow.Afternoon)]
    [InlineData(18, 0, 0, EDepartureTimeWindow.Evening)]
    [InlineData(23, 59, 0, EDepartureTimeWindow.Evening)]
    // Cross-midnight positive offsets
    [InlineData(21, 59, 120, EDepartureTimeWindow.Evening)] // 23:59 local
    [InlineData(22, 0, 120, EDepartureTimeWindow.Night)]    // 00:00 local
    [InlineData(22, 30, 120, EDepartureTimeWindow.Night)]   // 00:30 local
    // Cross-midnight negative offsets
    [InlineData(0, 0, -1, EDepartureTimeWindow.Evening)]    // 23:59 local
    [InlineData(1, 30, -180, EDepartureTimeWindow.Evening)] // 22:30 local
    [InlineData(7, 30, -180, EDepartureTimeWindow.Night)]   // 04:30 local
    // Half-hour offset (+05:30)
    [InlineData(0, 29, 330, EDepartureTimeWindow.Night)]    // 05:59 local
    [InlineData(0, 30, 330, EDepartureTimeWindow.Morning)]  // 06:00 local
    // Extreme boundaries (-12:00 and +14:00)
    [InlineData(11, 59, -720, EDepartureTimeWindow.Evening)] // 23:59 local
    [InlineData(12, 0, -720, EDepartureTimeWindow.Night)]    // 00:00 local
    [InlineData(10, 0, 840, EDepartureTimeWindow.Night)]     // 00:00 local next day
    [InlineData(9, 59, 840, EDepartureTimeWindow.Evening)]   // 23:59 local
    public void GetWindowForUtc_RespectsWindowAndCrossMidnightOffsetBoundaries(
        int utcHour,
        int utcMinute,
        int utcOffsetMinutes,
        EDepartureTimeWindow expected)
    {
        var startAtUtc = new DateTime(2027, 6, 15, utcHour, utcMinute, 0, DateTimeKind.Utc);
        DepartureTimeWindowHelper.GetWindowForUtc(startAtUtc, utcOffsetMinutes).Should().Be(expected);
    }

    [Fact]
    public void FilterAndPageCorridorCandidates_FiltersOffersAndNeedsByDepartureWindowsAndOffset()
    {
        var nightUtcCrossMidnight = new DateTime(2027, 6, 15, 22, 30, 0, DateTimeKind.Utc); // 00:30 at +120 (Night)
        var morningAtPlus120 = new DateTime(2027, 6, 15, 4, 30, 0, DateTimeKind.Utc);       // 06:30 at +120 (Morning)
        var eveningAtPlus120 = new DateTime(2027, 6, 15, 16, 30, 0, DateTimeKind.Utc);      // 18:30 at +120 (Evening)

        var nightId = Guid.NewGuid();
        var morningId = Guid.NewGuid();
        var eveningId = Guid.NewGuid();

        var candidates = new[]
        {
            new CorridorCandidate
            {
                Id = nightId,
                StartLat = 59.437,
                StartLng = 24.7536,
                DestLat = 58.378,
                DestLng = 26.729,
                AvailableSeatCount = 3,
                Price = 10m,
                StartAt = nightUtcCrossMidnight
            },
            new CorridorCandidate
            {
                Id = morningId,
                StartLat = 59.437,
                StartLng = 24.7536,
                DestLat = 58.378,
                DestLng = 26.729,
                AvailableSeatCount = 3,
                Price = 10m,
                StartAt = morningAtPlus120
            },
            new CorridorCandidate
            {
                Id = eveningId,
                StartLat = 59.437,
                StartLng = 24.7536,
                DestLat = 58.378,
                DestLng = 26.729,
                AvailableSeatCount = 3,
                Price = 10m,
                StartAt = eveningAtPlus120
            }
        };

        var filter = new AdFilterParams
        {
            OriginLat = 59.437,
            OriginLng = 24.7536,
            DestLat = 58.378,
            DestLng = 26.729,
            DepartureWindows = ["Night", "Evening"],
            UtcOffsetMinutes = 120
        };

        var (offerIds, offerTotal) = TransportAdQueryHelper.FilterAndPageCorridorCandidates(
            candidates, filter, page: 1, pageSize: 10, isOfferCorridor: true);
        offerTotal.Should().Be(2);
        offerIds.Should().BeEquivalentTo([nightId, eveningId]);

        var (needIds, needTotal) = TransportAdQueryHelper.FilterAndPageCorridorCandidates(
            candidates, filter, page: 1, pageSize: 10, isOfferCorridor: false);
        needTotal.Should().Be(2);
        needIds.Should().BeEquivalentTo([nightId, eveningId]);
    }
}