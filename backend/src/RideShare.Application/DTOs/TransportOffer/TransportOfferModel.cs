using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.TransportOffer;

public class TransportOfferModel
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? ScheduleId { get; set; }
    public Guid? StartLocationId { get; set; }
    public Guid? DestinationLocationId { get; set; }
    public Guid? VehicleId { get; set; }
    public MaskedLocationModel? StartLocation { get; set; }
    public MaskedLocationModel? DestinationLocation { get; set; }
    public List<StopLocationModel>? StopLocations { get; set; }
    public MaskedVehicleModel? Vehicle { get; set; }
    public int AvailableSeatCount { get; set; }
    public int RemainingSeatCount { get; set; }
    public List<int>? LegRemainingSeatCounts { get; set; }
    public decimal Price { get; set; }

    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public List<string> AcceptedPaymentMethods { get; set; } = new();
    public string? PaymentInstructions { get; set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsOwner { get; set; }
    public int PriorCompletedRidesWithViewer { get; set; }
    public bool ContactUnlocked { get; set; }
    public int ActiveMatchCount { get; set; }
    public bool IsOnWaitlist { get; set; }
    public int WaitlistCount { get; set; }
    public int? WaitlistRequestedSeats { get; set; }
    public List<Guid>? BookedStopIds { get; set; }
    public PosterContactModel? Poster { get; set; }
    public List<ConfirmedPassengerModel>? ConfirmedPassengers { get; set; }
    public bool? HasBlockedCoPassenger { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool InstantBookEnabled { get; set; }
    public bool InstantBookVerifiedOnly { get; set; }
    public bool InstantBookExcludeRecentNoShows { get; set; }
    public decimal? InstantBookMinRating { get; set; }
    public bool? InstantBookEligible { get; set; }

    [OpenApiStringEnum(
        InstantBookEligibilityHelper.EmailNotVerifiedReason,
        InstantBookEligibilityHelper.MinRatingNotMetReason,
        InstantBookEligibilityHelper.EmailNotVerifiedAndMinRatingNotMetReason,
        InstantBookEligibilityHelper.ReliabilityGuardrailNotMetReason)]
    public string? InstantBookIneligibleReason { get; set; }
}