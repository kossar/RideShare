using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public class TransportMatchModel
{
    public Guid Id { get; set; }
    public Guid TransportNeedId { get; set; }
    public Guid TransportOfferId { get; set; }
    public Guid SubmitterUserId { get; set; }

    [OpenApiStringEnum(typeof(ETransportStatus))]
    public string Status { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public DateTime? DecisionCutoffAtUtc { get; set; }
    public int PersonCount { get; set; }
    public int AvailableSeatCount { get; set; }
    public decimal Price { get; set; }

    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public List<string> AcceptedPaymentMethods { get; set; } = new();
    public string? PaymentInstructions { get; set; }
    public MatchedStopModel? MatchedPickupStop { get; set; }
    public MatchedStopModel? MatchedDropoffStop { get; set; }
    public DateTime? EstimatedPickupAt { get; set; }
    public decimal? SegmentPrice { get; set; }
    public int? LegRemainingSeatCount { get; set; }
    public string? Description { get; set; }
    public string? CancellationReason { get; set; }
    public string? NoShowReason { get; set; }
    public MaskedVehicleModel? Vehicle { get; set; }
    public PosterContactModel? Submitter { get; set; }
    public int PriorCompletedRidesWithViewer { get; set; }
    public bool ContactUnlocked { get; set; }
    public bool CanDecide { get; set; }
    public bool CanCancel { get; set; }
    public bool CanComplete { get; set; }
    public bool CanReportNoShow { get; set; }
    public bool CanDisputeNoShow { get; set; }
    public bool HasDisputedNoShow { get; set; }
    public bool CanReview { get; set; }
    public bool HasReviewed { get; set; }
    public bool CanConfirmAttendance { get; set; }
    public bool CanCheckIn { get; set; }
    public RideCheckInModel? DriverCheckIn { get; set; }
    public RideCheckInModel? PassengerCheckIn { get; set; }
    public LiveLocationModel? LiveLocation { get; set; }
    public int UnreadMessageCount { get; set; }
    public bool InstantBookFallback { get; set; }

    [OpenApiStringEnum(
        "EmailNotVerified",
        "MinRatingNotMet",
        "EmailNotVerifiedAndMinRatingNotMet",
        "PriceBelowListedFare",
        "ScheduleConflict",
        "ReliabilityGuardrailNotMet")]
    public string? InstantBookFallbackReason { get; set; }
}