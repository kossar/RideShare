using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Domain.ValueObjects;

namespace RideShare.Domain.Entities;

public class Transport : DomainEntity
{
    public const int MaxReasonLength = 300;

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
    public ETransportStatus Status { get; private set; } = ETransportStatus.Submitted;
    public string? CancellationReason { get; private set; }
    public Guid? CancelledByUserId { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public bool IsLateCancellation { get; private set; }
    public DateTime? RespondedAt { get; private set; }
    public bool WasAccepted { get; private set; }
    public Guid? NoShowReportedByUserId { get; private set; }
    public DateTime? NoShowReportedAt { get; private set; }
    public string? NoShowReason { get; private set; }
    public DateTime? ReviewRemindersClaimedUntilUtc { get; private set; }
    public DateTime? ReviewRemindersProcessedAt { get; private set; }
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

    public void ConfirmInstantBooking()
    {
        EnsureNotDeleted();
        EnsureStatus(ETransportStatus.Submitted, nameof(ConfirmInstantBooking));

        Status = ETransportStatus.Accepted;
        WasAccepted = true;
    }

    public void Accept(DateTime respondedAtUtc)
    {
        EnsureNotDeleted();
        EnsureStatus(ETransportStatus.Submitted, nameof(Accept));

        Status = ETransportStatus.Accepted;
        WasAccepted = true;
        RespondedAt = NormalizeUtc(respondedAtUtc);
    }

    public void Decline(DateTime respondedAtUtc)
    {
        EnsureNotDeleted();
        EnsureStatus(ETransportStatus.Submitted, nameof(Decline));

        Status = ETransportStatus.Denied;
        WasAccepted = false;
        RespondedAt = NormalizeUtc(respondedAtUtc);
    }

    public void Cancel(
        string? reason = null,
        Guid? cancelledByUserId = null,
        DateTime? cancelledAtUtc = null,
        bool isLateCancellation = false)
    {
        EnsureNotDeleted();
        if (Status != ETransportStatus.Submitted && Status != ETransportStatus.Accepted)
        {
            throw new InvalidOperationException($"Cannot cancel a transport in status '{Status}'.");
        }

        if (cancelledByUserId.HasValue && cancelledByUserId.Value == Guid.Empty)
        {
            throw new ArgumentException("CancelledByUserId cannot be empty.", nameof(cancelledByUserId));
        }

        if (cancelledByUserId.HasValue != cancelledAtUtc.HasValue)
        {
            throw new ArgumentException("CancelledByUserId and CancelledAtUtc must both be provided or both be null.");
        }

        if (Status == ETransportStatus.Submitted && isLateCancellation)
        {
            throw new InvalidOperationException("A submitted transport cannot be marked as a late cancellation.");
        }

        var normalizedReason = NormalizeOptionalReason(reason, nameof(reason));

        WasAccepted = Status == ETransportStatus.Accepted;
        Status = ETransportStatus.Cancelled;
        CancellationReason = normalizedReason;
        CancelledByUserId = cancelledByUserId;
        CancelledAt = cancelledAtUtc.HasValue ? NormalizeUtc(cancelledAtUtc.Value) : null;
        IsLateCancellation = isLateCancellation;
    }

    public void Complete(DateTime? reviewRemindersClaimedUntilUtc = null)
    {
        EnsureNotDeleted();
        EnsureStatus(ETransportStatus.Accepted, nameof(Complete));

        Status = ETransportStatus.Completed;
        WasAccepted = true;
        ReviewRemindersClaimedUntilUtc = reviewRemindersClaimedUntilUtc.HasValue
            ? NormalizeUtc(reviewRemindersClaimedUntilUtc.Value)
            : null;
    }

    public void ReportNoShow(Guid reportedByUserId, DateTime reportedAtUtc, string? reason = null)
    {
        EnsureNotDeleted();
        EnsureStatus(ETransportStatus.Accepted, nameof(ReportNoShow));

        if (reportedByUserId == Guid.Empty)
        {
            throw new ArgumentException("ReportedByUserId cannot be empty.", nameof(reportedByUserId));
        }

        var normalizedReason = NormalizeOptionalReason(reason, nameof(reason));

        Status = ETransportStatus.NoShow;
        WasAccepted = true;
        NoShowReportedByUserId = reportedByUserId;
        NoShowReportedAt = NormalizeUtc(reportedAtUtc);
        NoShowReason = normalizedReason;
    }

    public void RestoreCompletedFromNoShow()
    {
        EnsureNotDeleted();
        EnsureStatus(ETransportStatus.NoShow, nameof(RestoreCompletedFromNoShow));

        Status = ETransportStatus.Completed;
        WasAccepted = true;
        NoShowReportedByUserId = null;
        NoShowReportedAt = null;
        NoShowReason = null;
    }

    public void Expire()
    {
        EnsureNotDeleted();
        EnsureStatus(ETransportStatus.Submitted, nameof(Expire));

        Status = ETransportStatus.Expired;
        WasAccepted = false;
    }

    public bool TryClaimReviewReminders(DateTime utcNow, DateTime leaseUntilUtc)
    {
        var normalizedNow = NormalizeUtc(utcNow);
        if (IsDeleted
            || Status != ETransportStatus.Completed
            || ReviewRemindersProcessedAt != null
            || (ReviewRemindersClaimedUntilUtc != null && ReviewRemindersClaimedUntilUtc > normalizedNow))
        {
            return false;
        }

        ReviewRemindersClaimedUntilUtc = NormalizeUtc(leaseUntilUtc);
        return true;
    }

    public void ReleaseReviewRemindersClaim()
    {
        if (ReviewRemindersProcessedAt == null)
        {
            ReviewRemindersClaimedUntilUtc = null;
        }
    }

    public void MarkReviewRemindersProcessed(DateTime processedAtUtc)
    {
        EnsureNotDeleted();
        EnsureStatus(ETransportStatus.Completed, nameof(MarkReviewRemindersProcessed));

        if (ReviewRemindersProcessedAt != null)
        {
            return;
        }

        ReviewRemindersProcessedAt = NormalizeUtc(processedAtUtc);
        ReviewRemindersClaimedUntilUtc = null;
    }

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

    private void EnsureNotDeleted()
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot transition a deleted transport.");
        }
    }

    private void EnsureStatus(ETransportStatus expectedStatus, string operation)
    {
        if (Status != expectedStatus)
        {
            throw new InvalidOperationException(
                $"Cannot execute '{operation}' when transport status is '{Status}' (expected '{expectedStatus}').");
        }
    }

    private static DateTime NormalizeUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static string? NormalizeOptionalReason(string? reason, string paramName)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        var trimmed = reason.Trim();
        if (trimmed.Length > MaxReasonLength)
        {
            throw new ArgumentException($"Reason cannot exceed {MaxReasonLength} characters.", paramName);
        }

        return trimmed;
    }
}