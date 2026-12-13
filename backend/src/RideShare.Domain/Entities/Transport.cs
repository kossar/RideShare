using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Domain.ValueObjects;

namespace RideShare.Domain.Entities;

public class Transport : DomainEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid TransportNeedId { get; set; }
    public TransportNeed? TransportNeed { get; set; }
    public Guid TransportOfferId { get; set; }
    public TransportOffer? TransportOffer { get; set; }
    public Guid? PickupStopId { get; set; }
    public TransportOfferStop? PickupStop { get; set; }
    public Guid? DropoffStopId { get; set; }
    public TransportOfferStop? DropoffStop { get; set; }
    public DateTime? EstimatedPickupAt { get; set; }
    public ETransportStatus Status { get; set; }
    public string? CancellationReason { get; set; }
    public Guid? CancelledByUserId { get; set; }
    public DateTime? CancelledAt { get; set; }
    public bool IsLateCancellation { get; set; }
    public DateTime? RespondedAt { get; set; }
    public bool WasAccepted { get; set; }
    public Guid? NoShowReportedByUserId { get; set; }
    public DateTime? NoShowReportedAt { get; set; }
    public string? NoShowReason { get; set; }
    public DateTime? ReviewRemindersClaimedUntilUtc { get; set; }
    public DateTime? ReviewRemindersProcessedAt { get; set; }
    public ECheckInStatus DriverCheckInStatus { get; private set; } = ECheckInStatus.None;
    public int? DriverCheckInDelayMinutes { get; private set; }
    public DateTime? DriverCheckInUpdatedAtUtc { get; private set; }
    public ECheckInStatus PassengerCheckInStatus { get; private set; } = ECheckInStatus.None;
    public int? PassengerCheckInDelayMinutes { get; private set; }
    public DateTime? PassengerCheckInUpdatedAtUtc { get; private set; }

    public ICollection<ChatMessage>? ChatMessages { get; set; }
    public ICollection<Review>? Reviews { get; set; }
    public ICollection<DepartureReminderLog>? DepartureReminderLogs { get; set; }
    public ICollection<TripShare>? TripShares { get; set; }
    public ICollection<Report>? Reports { get; set; }

    public RideCheckIn GetDriverCheckIn() =>
        RideCheckIn.FromPersisted(DriverCheckInStatus, DriverCheckInDelayMinutes, DriverCheckInUpdatedAtUtc);

    public RideCheckIn GetPassengerCheckIn() =>
        RideCheckIn.FromPersisted(PassengerCheckInStatus, PassengerCheckInDelayMinutes, PassengerCheckInUpdatedAtUtc);

    public void RecordDriverCheckIn(RideCheckIn checkIn)
    {
        ArgumentNullException.ThrowIfNull(checkIn);
        DriverCheckInStatus = checkIn.Status;
        DriverCheckInDelayMinutes = checkIn.DelayMinutes;
        DriverCheckInUpdatedAtUtc = checkIn.UpdatedAtUtc;
    }

    public void RecordPassengerCheckIn(RideCheckIn checkIn)
    {
        ArgumentNullException.ThrowIfNull(checkIn);
        PassengerCheckInStatus = checkIn.Status;
        PassengerCheckInDelayMinutes = checkIn.DelayMinutes;
        PassengerCheckInUpdatedAtUtc = checkIn.UpdatedAtUtc;
    }
}