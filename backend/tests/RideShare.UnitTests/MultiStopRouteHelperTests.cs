using FluentAssertions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Validators;
using Xunit;

namespace RideShare.UnitTests;

public class MultiStopRouteHelperTests
{
    private const double TallinnLat = 59.4370;
    private const double TallinnLon = 24.7536;
    private const double PaideLat = 58.8856;
    private const double PaideLon = 25.5572;
    private const double PoltsamaaLat = 58.6525;
    private const double PoltsamaaLon = 25.9706;
    private const double TartuLat = 58.3780;
    private const double TartuLon = 26.7290;

    [Fact]
    public void ResolveSegmentBounds_ValidatesForwardOrderAndStopOwnership()
    {
        var stop1 = new RouteStopInfo(Guid.NewGuid(), 0, "Paide", "Kesk 1", PaideLat, PaideLon, 60, null);
        var stop2 = new RouteStopInfo(Guid.NewGuid(), 1, "Põltsamaa", "Lossi 1", PoltsamaaLat, PoltsamaaLon, 90, null);
        var stops = new List<RouteStopInfo> { stop1, stop2 };

        MultiStopRouteHelper.ResolveSegmentBounds(stops, null, null)
            .Should().Be((0, 3, SegmentResolutionError.None));

        MultiStopRouteHelper.ResolveSegmentBounds(stops, stop1.Id, stop2.Id)
            .Should().Be((1, 2, SegmentResolutionError.None));

        MultiStopRouteHelper.ResolveSegmentBounds(stops, null, stop1.Id)
            .Should().Be((0, 1, SegmentResolutionError.None));

        MultiStopRouteHelper.ResolveSegmentBounds(stops, stop2.Id, null)
            .Should().Be((2, 3, SegmentResolutionError.None));

        MultiStopRouteHelper.ResolveSegmentBounds(stops, stop2.Id, stop1.Id)
            .Error.Should().Be(SegmentResolutionError.InvalidStopOrder);

        MultiStopRouteHelper.ResolveSegmentBounds(stops, stop1.Id, stop1.Id)
            .Error.Should().Be(SegmentResolutionError.InvalidStopOrder);

        MultiStopRouteHelper.ResolveSegmentBounds(stops, Guid.NewGuid(), null)
            .Error.Should().Be(SegmentResolutionError.PickupStopNotFound);

        MultiStopRouteHelper.ResolveSegmentBounds(stops, null, Guid.NewGuid())
            .Error.Should().Be(SegmentResolutionError.DropoffStopNotFound);
    }

    [Fact]
    public void ComputeLegRemainingSeats_FreesMidRouteSeatsForNonOverlappingSegments()
    {
        var paideId = Guid.NewGuid();
        var poltsamaaId = Guid.NewGuid();
        var stops = new List<RouteStopInfo>
        {
            new(paideId, 0, "Paide", null, PaideLat, PaideLon, 60, null),
            new(poltsamaaId, 1, "Põltsamaa", null, PoltsamaaLat, PoltsamaaLon, 90, null)
        };

        // 2-seat offer: Passenger A takes 2 seats Tallinn -> Paide, Passenger B takes 1 seat Põltsamaa -> Tartu
        var bookings = new List<BookedSegmentInfo>
        {
            new(null, paideId, 2),
            new(poltsamaaId, null, 1)
        };

        var remaining = MultiStopRouteHelper.ComputeLegRemainingSeats(2, stops, bookings);
        remaining.Should().Equal([0, 2, 1]);

        // Leg Paide -> Põltsamaa has 2 seats; Paide -> Tartu has min(2, 1) = 1 seat; Tallinn -> Paide has 0
        MultiStopRouteHelper.GetSegmentRemainingSeats(remaining, 1, 2).Should().Be(2);
        MultiStopRouteHelper.GetSegmentRemainingSeats(remaining, 1, 3).Should().Be(1);
        MultiStopRouteHelper.GetSegmentRemainingSeats(remaining, 0, 2).Should().Be(0);
    }

    [Fact]
    public void ComputeLegOccupiedSeats_DetectsOverlapExceedingCapacityAfterStopReorder()
    {
        var stopAId = Guid.NewGuid();
        var stopBId = Guid.NewGuid();
        var originalStops = new List<RouteStopInfo>
        {
            new(stopAId, 0, "Paide", null, PaideLat, PaideLon, 60, null),
            new(stopBId, 1, "Põltsamaa", null, PoltsamaaLat, PoltsamaaLon, 90, null)
        };
        var reorderedStops = new List<RouteStopInfo>
        {
            new(stopBId, 0, "Põltsamaa", null, PoltsamaaLat, PoltsamaaLon, 60, null),
            new(stopAId, 1, "Paide", null, PaideLat, PaideLon, 90, null),
            new(Guid.Empty, 2, "NewStop", null, null, null, 110, null)
        };

        var bookings = new List<BookedSegmentInfo>
        {
            new(null, stopAId, 1),
            new(stopBId, null, 1)
        };

        MultiStopRouteHelper.ComputeLegOccupiedSeats(originalStops, bookings)
            .Should().Equal([1, 0, 1]);

        MultiStopRouteHelper.ComputeLegOccupiedSeats(reorderedStops, bookings)
            .Should().Equal([1, 2, 1, 1]);
    }

    [Fact]
    public void ComputeSegmentPrice_ProratesViaHaversineKmWhenOmitted_AndHonorsExplicitStopPrice()
    {
        var start = new RouteEndpointInfo("Tallinn", null, TallinnLat, TallinnLon);
        var dest = new RouteEndpointInfo("Tartu", null, TartuLat, TartuLon);
        var paideStop = new RouteStopInfo(Guid.NewGuid(), 0, "Paide", null, PaideLat, PaideLon, 60, null);
        var poltsamaaStop = new RouteStopInfo(Guid.NewGuid(), 1, "Põltsamaa", null, PoltsamaaLat, PoltsamaaLon, 90, null);

        var stops = new List<RouteStopInfo> { paideStop, poltsamaaStop };
        var cumPrices = MultiStopRouteHelper.ComputeCumulativePricesFromStart(20m, start, stops, dest);

        cumPrices[0].Should().Be(0m);
        cumPrices[3].Should().Be(20m);
        // Paide is roughly halfway Tallinn -> Tartu (~80 km of ~165 km)
        cumPrices[1].Should().BeInRange(8.5m, 11.5m);
        cumPrices[2].Should().BeInRange(cumPrices[1], 19m);

        var paideToTartu = MultiStopRouteHelper.ComputeSegmentPrice(20m, start, stops, dest, 1, 3);
        var tallinnToPaide = MultiStopRouteHelper.ComputeSegmentPrice(20m, start, stops, dest, 0, 1);
        (tallinnToPaide + paideToTartu).Should().Be(20m);

        // Explicit PriceFromStart overrides proration
        var explicitStops = new List<RouteStopInfo>
        {
            paideStop with { PriceFromStart = 7m },
            poltsamaaStop with { PriceFromStart = 12m }
        };
        MultiStopRouteHelper.ComputeSegmentPrice(20m, start, explicitStops, dest, 0, 1).Should().Be(7m);
        MultiStopRouteHelper.ComputeSegmentPrice(20m, start, explicitStops, dest, 1, 2).Should().Be(5m);
        MultiStopRouteHelper.ComputeSegmentPrice(20m, start, explicitStops, dest, 1, 3).Should().Be(13m);
    }

    [Fact]
    public void SingleSidedCorridor_ExcludesReverseEndpointMatches()
    {
        // Tallinn -> Tartu offer: origin-only search at Tartu must NOT match (ride ends in Tartu)
        GeoCorridorMath.IsOfferOriginInCorridor(
            TallinnLat, TallinnLon, TartuLat, TartuLon, null,
            TartuLat, TartuLon, maxDetourKm: 25.0).Should().BeFalse();

        // Tallinn -> Tartu offer: origin-only search at Paide MUST match
        GeoCorridorMath.IsOfferOriginInCorridor(
            TallinnLat, TallinnLon, TartuLat, TartuLon, null,
            PaideLat, PaideLon, maxDetourKm: 25.0).Should().BeTrue();

        // Tallinn -> Tartu offer: dest-only search at Tallinn must NOT match (ride starts in Tallinn)
        GeoCorridorMath.IsOfferDestInCorridor(
            TallinnLat, TallinnLon, TartuLat, TartuLon, null,
            TallinnLat, TallinnLon, maxDetourKm: 25.0).Should().BeFalse();

        // Tallinn -> Tartu offer: dest-only search at Tartu MUST match
        GeoCorridorMath.IsOfferDestInCorridor(
            TallinnLat, TallinnLon, TartuLat, TartuLon, null,
            TartuLat, TartuLon, maxDetourKm: 25.0).Should().BeTrue();
    }

    [Fact]
    public void Validators_EnforceStopPriceFromStartAndRequestStopIds()
    {
        var offerValidator = new CreateUpdateTransportOfferModelValidator();
        var offer = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "VW", Model = "Golf", Number = "111AAA" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            StopLocations =
            [
                new StopLocationModel { OrderIndex = 0, City = "Paide", PriceFromStart = 8m },
                new StopLocationModel { OrderIndex = 1, City = "Põltsamaa", PriceFromStart = 11m }
            ]
        };
        offerValidator.Validate(offer).IsValid.Should().BeTrue();

        // Decreasing stop price rejected
        offer.StopLocations[1].PriceFromStart = 5m;
        offerValidator.Validate(offer).IsValid.Should().BeFalse();

        // Exceeding offer total price rejected
        offer.StopLocations[1].PriceFromStart = 18m;
        offerValidator.Validate(offer).IsValid.Should().BeFalse();

        var requestValidator = new RequestForOfferRequestValidator();
        var stopA = Guid.NewGuid();
        var stopB = Guid.NewGuid();
        requestValidator.Validate(new RequestForOfferRequest { PersonCount = 1, PickupStopId = stopA, DropoffStopId = stopB }).IsValid.Should().BeTrue();
        requestValidator.Validate(new RequestForOfferRequest { PersonCount = 1, PickupStopId = stopA, DropoffStopId = stopA }).IsValid.Should().BeFalse();
        requestValidator.Validate(new RequestForOfferRequest { PersonCount = 1, PickupStopId = Guid.Empty }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void AdFilterParams_HasSegmentSearch_DetectsCityAndCorridorFiltersOnly()
    {
        new AdFilterParams { MaxPrice = 10m }.HasSegmentSearch().Should().BeFalse();
        new AdFilterParams { OriginCity = "Paide", MaxPrice = 10m }.HasSegmentSearch().Should().BeTrue();
        new AdFilterParams { DestinationCity = "Tartu", MaxPrice = 10m }.HasSegmentSearch().Should().BeTrue();
        new AdFilterParams { OriginLat = 58.88, OriginLng = 25.55, MaxPrice = 10m }.HasSegmentSearch().Should().BeTrue();
        new AdFilterParams { DestLat = 58.37, DestLng = 26.72, MaxPrice = 10m }.HasSegmentSearch().Should().BeTrue();
    }

    [Fact]
    public void OneSidedCorridorWithCityText_EnforcesForwardOrder_AndRejectsReverseOrSameStop()
    {
        // Route A -> B -> C -> D: Tallinn -> Paide -> Põltsamaa -> Tartu
        var start = new RouteEndpointInfo("Tallinn", null, TallinnLat, TallinnLon);
        var dest = new RouteEndpointInfo("Tartu", null, TartuLat, TartuLon);
        var stops = new List<RouteStopInfo>
        {
            new(Guid.NewGuid(), 0, "Paide", null, PaideLat, PaideLon, 60, null),
            new(Guid.NewGuid(), 1, "Põltsamaa", null, PoltsamaaLat, PoltsamaaLon, 90, null)
        };

        // Reverse: Origin = C (coords), DestinationCity = B (text)
        foreach (var detourKm in new[] { 25.0, 50.0 })
        {
            MultiStopRouteHelper.MatchesOriginCorridorWithDestinationCity(
                start, stops, dest, PoltsamaaLat, PoltsamaaLon, "Paide", detourKm).Should().BeFalse();

            MultiStopRouteHelper.FindMatchedSegmentIndices(
                start, stops, dest,
                originCity: null, destinationCity: "Paide",
                originLat: PoltsamaaLat, originLng: PoltsamaaLon,
                destLat: null, destLng: null,
                maxDetourKm: detourKm).Should().BeNull();

            MultiStopRouteHelper.FindMatchedSegmentIndices(
                start, stops, dest,
                originCity: "Põltsamaa", destinationCity: "Paide",
                originLat: PoltsamaaLat, originLng: PoltsamaaLon,
                destLat: null, destLng: null,
                maxDetourKm: detourKm).Should().BeNull();
        }

        // Reverse: Dest = B (coords), OriginCity = C (text)
        foreach (var detourKm in new[] { 25.0, 50.0 })
        {
            MultiStopRouteHelper.MatchesOriginCityWithDestCorridor(
                start, stops, dest, "Põltsamaa", PaideLat, PaideLon, detourKm).Should().BeFalse();

            MultiStopRouteHelper.FindMatchedSegmentIndices(
                start, stops, dest,
                originCity: "Põltsamaa", destinationCity: null,
                originLat: null, originLng: null,
                destLat: PaideLat, destLng: PaideLon,
                maxDetourKm: detourKm).Should().BeNull();

            MultiStopRouteHelper.FindMatchedSegmentIndices(
                start, stops, dest,
                originCity: "Põltsamaa", destinationCity: "Paide",
                originLat: null, originLng: null,
                destLat: PaideLat, destLng: PaideLon,
                maxDetourKm: detourKm).Should().BeNull();
        }

        // Same-stop rejected in both directions
        MultiStopRouteHelper.MatchesOriginCorridorWithDestinationCity(
            start, stops, dest, PaideLat, PaideLon, "Paide", 25.0).Should().BeFalse();
        MultiStopRouteHelper.FindMatchedSegmentIndices(
            start, stops, dest, null, "Paide", PaideLat, PaideLon, null, null, 25.0).Should().BeNull();

        MultiStopRouteHelper.MatchesOriginCityWithDestCorridor(
            start, stops, dest, "Põltsamaa", PoltsamaaLat, PoltsamaaLon, 25.0).Should().BeFalse();
        MultiStopRouteHelper.FindMatchedSegmentIndices(
            start, stops, dest, "Põltsamaa", null, null, null, PoltsamaaLat, PoltsamaaLon, 25.0).Should().BeNull();

        // Forward: Origin = B (coords), DestinationCity = C (text)
        MultiStopRouteHelper.MatchesOriginCorridorWithDestinationCity(
            start, stops, dest, PaideLat, PaideLon, "Põltsamaa", 25.0).Should().BeTrue();
        MultiStopRouteHelper.FindMatchedSegmentIndices(
            start, stops, dest, null, "Põltsamaa", PaideLat, PaideLon, null, null, 25.0).Should().Be((1, 2));

        // Forward: OriginCity = B (text), Dest = C (coords)
        MultiStopRouteHelper.MatchesOriginCityWithDestCorridor(
            start, stops, dest, "Paide", PoltsamaaLat, PoltsamaaLon, 25.0).Should().BeTrue();
        MultiStopRouteHelper.FindMatchedSegmentIndices(
            start, stops, dest, "Paide", null, null, null, PoltsamaaLat, PoltsamaaLon, 25.0).Should().Be((1, 2));
    }

    [Fact]
    public void OneSidedCorridorWithCityText_HandlesStopsWithoutCoordinates()
    {
        // Route A (coords) -> B (no coords) -> C (coords) -> D (coords)
        var start = new RouteEndpointInfo("Tallinn", null, TallinnLat, TallinnLon);
        var dest = new RouteEndpointInfo("Tartu", null, TartuLat, TartuLon);
        var stops = new List<RouteStopInfo>
        {
            new(Guid.NewGuid(), 0, "Paide", null, null, null, 60, null),
            new(Guid.NewGuid(), 1, "Põltsamaa", null, PoltsamaaLat, PoltsamaaLon, 90, null)
        };

        // Reverse: Origin = C (coords), DestinationCity = B (no coords)
        MultiStopRouteHelper.MatchesOriginCorridorWithDestinationCity(
            start, stops, dest, PoltsamaaLat, PoltsamaaLon, "Paide", 25.0).Should().BeFalse();
        MultiStopRouteHelper.FindMatchedSegmentIndices(
            start, stops, dest, null, "Paide", PoltsamaaLat, PoltsamaaLon, null, null, 25.0).Should().BeNull();

        // Forward: Origin = A (coords), DestinationCity = B (no coords)
        MultiStopRouteHelper.MatchesOriginCorridorWithDestinationCity(
            start, stops, dest, TallinnLat, TallinnLon, "Paide", 25.0).Should().BeTrue();
        MultiStopRouteHelper.FindMatchedSegmentIndices(
            start, stops, dest, null, "Paide", TallinnLat, TallinnLon, null, null, 25.0).Should().Be((0, 1));

        // Reverse: OriginCity = B (no coords), Dest = A (coords)
        MultiStopRouteHelper.MatchesOriginCityWithDestCorridor(
            start, stops, dest, "Paide", TallinnLat, TallinnLon, 25.0).Should().BeFalse();
        MultiStopRouteHelper.FindMatchedSegmentIndices(
            start, stops, dest, "Paide", null, null, null, TallinnLat, TallinnLon, 25.0).Should().BeNull();

        // Forward: OriginCity = B (no coords), Dest = C (coords)
        MultiStopRouteHelper.MatchesOriginCityWithDestCorridor(
            start, stops, dest, "Paide", PoltsamaaLat, PoltsamaaLon, 25.0).Should().BeTrue();
        MultiStopRouteHelper.FindMatchedSegmentIndices(
            start, stops, dest, "Paide", null, null, null, PoltsamaaLat, PoltsamaaLon, 25.0).Should().Be((1, 2));
    }
}