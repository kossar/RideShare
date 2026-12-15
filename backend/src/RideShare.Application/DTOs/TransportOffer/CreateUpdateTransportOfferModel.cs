using RideShare.Application.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.TransportOffer;

public class CreateUpdateTransportOfferModel : ITransportOfferRequest
{
    public Guid? StartLocationId { get; set; }
    public Guid? DestinationLocationId { get; set; }
    public Guid? VehicleId { get; set; }
    public CreateUpdateLocationModel? StartLocation { get; set; }
    public CreateUpdateLocationModel? DestinationLocation { get; set; }
    public List<StopLocationModel>? StopLocations { get; set; }
    public CreateUpdateVehicleModel? Vehicle { get; set; }
    public bool? SaveStartLocationToProfile { get; set; }
    public bool? SaveDestinationLocationToProfile { get; set; }
    public bool? SaveVehicleToProfile { get; set; }
    public int AvailableSeatCount { get; set; }
    public decimal Price { get; set; }

    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public List<string>? AcceptedPaymentMethods { get; set; }
    public string? PaymentInstructions { get; set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool InstantBookEnabled { get; set; }
    public bool InstantBookVerifiedOnly { get; set; }
    public bool InstantBookExcludeRecentNoShows { get; set; } = true;
    public decimal? InstantBookMinRating { get; set; }
    public List<DateTime>? RecurrenceDates { get; set; }
    public string? ScheduleName { get; set; }
}