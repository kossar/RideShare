using FluentAssertions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.Helpers;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class GeoCorridorMathTests
{
    private const double TallinnLat = 59.4370;
    private const double TallinnLon = 24.7536;
    private const double TartuLat = 58.3780;
    private const double TartuLon = 26.7290;
    private const double PaideLat = 58.8856;
    private const double PaideLon = 25.5572;
    private const double PoltsamaaLat = 58.6525;
    private const double PoltsamaaLon = 25.9706;
    private const double ParnuLat = 58.3859;
    private const double ParnuLon = 24.4971;

    [Fact]
    public void HaversineKm_TallinnToTartu_IsApproximately163KmStraightLine()
    {
        var km = GeoCorridorMath.HaversineKm(TallinnLat, TallinnLon, TartuLat, TartuLon);
        km.Should().BeInRange(158.0, 168.0);
    }

    [Fact]
    public void IsRideInCorridor_MatchesIntermediateEstonianTownsAlongTallinnToTartu()
    {
        GeoCorridorMath.IsRideInCorridor(
            PaideLat, PaideLon,
            PoltsamaaLat, PoltsamaaLon,
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeTrue();

        GeoCorridorMath.IsRideInCorridor(
            PaideLat, PaideLon,
            TartuLat, TartuLon,
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeTrue();
    }

    [Fact]
    public void IsRideInCorridor_ExcludesReverseDirectionAndOffRouteTowns()
    {
        // Reverse direction: Tartu -> Tallinn when searching Tallinn -> Tartu
        GeoCorridorMath.IsRideInCorridor(
            TartuLat, TartuLon,
            TallinnLat, TallinnLon,
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeFalse();

        // Off-route town: Pärnu -> Tartu is > 70 km off the Tallinn-Tartu corridor
        GeoCorridorMath.IsRideInCorridor(
            ParnuLat, ParnuLon,
            TartuLat, TartuLon,
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeFalse();
    }

    [Fact]
    public void IsRideInCorridor_HandlesNullCoordinatesAndZeroLengthSegment()
    {
        GeoCorridorMath.IsRideInCorridor(
            null, PaideLon,
            TartuLat, TartuLon,
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeFalse();

        // Zero-length search segment (within Tallinn) matches nearby ride
        GeoCorridorMath.IsRideInCorridor(
            TallinnLat, TallinnLon,
            TallinnLat + 0.01, TallinnLon + 0.01,
            TallinnLat, TallinnLon,
            TallinnLat, TallinnLon,
            maxDetourKm: 10.0).Should().BeTrue();
    }

    [Fact]
    public void AdFilterParamsValidator_RejectsPartialCorridorCoordinatesAndInvalidDetour()
    {
        var validator = new AdFilterParamsValidator();

        validator.Validate(new AdFilterParams
        {
            OriginLat = TallinnLat,
            OriginLng = TallinnLon
        }).IsValid.Should().BeFalse();

        validator.Validate(new AdFilterParams
        {
            OriginLat = TallinnLat,
            OriginLng = TallinnLon,
            DestLat = TartuLat,
            DestLng = TartuLon,
            MaxDetourKm = 250.0
        }).IsValid.Should().BeFalse();

        validator.Validate(new AdFilterParams
        {
            OriginLat = TallinnLat,
            OriginLng = TallinnLon,
            DestLat = TartuLat,
            DestLng = TartuLon,
            MaxDetourKm = 25.0
        }).IsValid.Should().BeTrue();
    }
}