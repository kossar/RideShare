using FluentAssertions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportOffer;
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
    private const double MaoLat = 58.9114;
    private const double MaoLon = 25.6186;
    private const double PaideLat = 58.8856;
    private const double PaideLon = 25.5572;
    private const double PoltsamaaLat = 58.6525;
    private const double PoltsamaaLon = 25.9706;
    private const double ViljandiLat = 58.3639;
    private const double ViljandiLon = 25.5900;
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
            OriginLat = TallinnLat
        }).IsValid.Should().BeFalse();

        validator.Validate(new AdFilterParams
        {
            DestLng = TartuLon
        }).IsValid.Should().BeFalse();

        // Single-sided origin-only and destination-only pairs are valid
        validator.Validate(new AdFilterParams
        {
            OriginLat = TallinnLat,
            OriginLng = TallinnLon
        }).IsValid.Should().BeTrue();

        validator.Validate(new AdFilterParams
        {
            DestLat = TartuLat,
            DestLng = TartuLon
        }).IsValid.Should().BeTrue();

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
            OriginLng = TartuLon,
            DestLat = TartuLat,
            DestLng = TartuLon,
            MaxDetourKm = 25.0
        }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void IsOfferInCorridor_MatchesSubSegmentsAlongLongHaulOffer_AndExcludesShortOrReverseOffers()
    {
        // Tallinn -> Tartu offer matches Paide -> Tartu search
        GeoCorridorMath.IsOfferInCorridor(
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            stopPoints: null,
            PaideLat, PaideLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeTrue();

        // Tallinn -> Tartu offer matches Mäo -> Põltsamaa search
        GeoCorridorMath.IsOfferInCorridor(
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            stopPoints: null,
            MaoLat, MaoLon,
            PoltsamaaLat, PoltsamaaLon,
            maxDetourKm: 25.0).Should().BeTrue();

        // Short Paide -> Põltsamaa offer does NOT falsely match Tallinn -> Tartu search
        GeoCorridorMath.IsOfferInCorridor(
            PaideLat, PaideLon,
            PoltsamaaLat, PoltsamaaLon,
            stopPoints: null,
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeFalse();

        // Tallinn -> Tartu offer does NOT match reverse Tartu -> Paide or Põltsamaa -> Paide searches
        GeoCorridorMath.IsOfferInCorridor(
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            stopPoints: null,
            TartuLat, TartuLon,
            PaideLat, PaideLon,
            maxDetourKm: 25.0).Should().BeFalse();

        GeoCorridorMath.IsOfferInCorridor(
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            stopPoints: null,
            PoltsamaaLat, PoltsamaaLon,
            PaideLat, PaideLon,
            maxDetourKm: 25.0).Should().BeFalse();
    }

    [Fact]
    public void IsOfferInCorridor_UsesOrderedStopWaypointsForDetourMatching()
    {
        // Direct Tallinn -> Tartu does not pass within 25 km of Viljandi (~40 km off direct line)
        GeoCorridorMath.IsOfferInCorridor(
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            stopPoints: null,
            ViljandiLat, ViljandiLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeFalse();

        // Tallinn -> Viljandi -> Tartu matches Viljandi -> Tartu and Tallinn -> Viljandi
        var stops = new[] { (ViljandiLat, ViljandiLon) };
        GeoCorridorMath.IsOfferInCorridor(
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            stops,
            ViljandiLat, ViljandiLon,
            TartuLat, TartuLon,
            maxDetourKm: 25.0).Should().BeTrue();

        GeoCorridorMath.IsOfferInCorridor(
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            stops,
            TallinnLat, TallinnLon,
            ViljandiLat, ViljandiLon,
            maxDetourKm: 25.0).Should().BeTrue();

        // Reverse order (Tartu -> Viljandi) on Tallinn -> Viljandi -> Tartu does not match
        GeoCorridorMath.IsOfferInCorridor(
            TallinnLat, TallinnLon,
            TartuLat, TartuLon,
            stops,
            TartuLat, TartuLon,
            ViljandiLat, ViljandiLon,
            maxDetourKm: 25.0).Should().BeFalse();
    }

    [Fact]
    public void CreateUpdateTransportOfferModelValidator_ValidatesStopLocations()
    {
        var validator = new CreateUpdateTransportOfferModelValidator();
        var validOffer = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new() { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 12,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            StopLocations = new List<StopLocationModel>
            {
                new()
                {
                    OrderIndex = 0,
                    City = "Paide",
                    Address = "Keskväljak 1",
                    Latitude = PaideLat,
                    Longitude = PaideLon,
                    EstimatedOffsetMinutes = 60
                }
            }
        };

        validator.Validate(validOffer).IsValid.Should().BeTrue();

        validOffer.StopLocations = new List<StopLocationModel>
        {
            new()
            {
                OrderIndex = 0,
                City = "Paide",
                Latitude = PaideLat,
                Longitude = null
            }
        };
        validator.Validate(validOffer).IsValid.Should().BeFalse();

        validOffer.StopLocations = Enumerable.Range(0, 11)
            .Select(i => new StopLocationModel { OrderIndex = i, City = $"Stop {i}" })
            .ToList();
        validator.Validate(validOffer).IsValid.Should().BeFalse();
    }
}