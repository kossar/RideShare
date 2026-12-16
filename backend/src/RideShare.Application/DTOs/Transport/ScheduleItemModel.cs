using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public class ScheduleItemModel
{
    public Guid Id { get; set; }
    public Guid TargetAdId { get; set; }
    public Guid? TransportNeedId { get; set; }
    public Guid? TransportOfferId { get; set; }

    [OpenApiStringEnum("Need", "Offer")]
    public string TargetAdType { get; set; } = default!;

    [OpenApiStringEnum("Passenger", "Driver")]
    public string Role { get; set; } = default!;

    [OpenApiStringEnum("Open", "Submitted", "Accepted", "Denied", "Completed", "Cancelled", "NoShow", "Expired")]
    public string Status { get; set; } = default!;
    public string OriginCity { get; set; } = default!;
    public string OriginAddress { get; set; } = default!;
    public string DestinationCity { get; set; } = default!;
    public string DestinationAddress { get; set; } = default!;
    public DateTime StartAt { get; set; }
    public DateTime? DecisionCutoffAtUtc { get; set; }
    public MatchedStopModel? MatchedPickupStop { get; set; }
    public MatchedStopModel? MatchedDropoffStop { get; set; }
    public DateTime? EstimatedPickupAt { get; set; }
    public decimal? SegmentPrice { get; set; }
    public int? LegRemainingSeatCount { get; set; }
    public decimal Price { get; set; }

    [OpenApiStringEnum(typeof(EPaymentMethod))]
    public List<string> AcceptedPaymentMethods { get; set; } = new();
    public string? PaymentInstructions { get; set; }
    public int SeatCount { get; set; }
    public Guid? CounterpartUserId { get; set; }
    public string? CounterpartName { get; set; }
    public string? CounterpartPhoneNumber { get; set; }
    public MaskedVehicleModel? Vehicle { get; set; }
    public string? CancellationReason { get; set; }
    public string? NoShowReason { get; set; }
    public int UnreadMessageCount { get; set; }
    public bool CanDecide { get; set; }
    public bool CanReview { get; set; }
    public bool HasReviewed { get; set; }
    public bool CanComplete { get; set; }
    public bool CanReportNoShow { get; set; }
    public bool CanDisputeNoShow { get; set; }
    public bool HasDisputedNoShow { get; set; }
    public bool CanConfirmAttendance { get; set; }
    public bool CanCheckIn { get; set; }
    public RideCheckInModel? DriverCheckIn { get; set; }
    public RideCheckInModel? PassengerCheckIn { get; set; }
    public bool CanShareLiveLocation { get; set; }
    public LiveLocationModel? LiveLocation { get; set; }
}