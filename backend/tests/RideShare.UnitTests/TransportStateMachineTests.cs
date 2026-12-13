using FluentAssertions;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class TransportStateMachineTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NewTransport_StartsInSubmittedState_WithConsistentDefaults()
    {
        var transport = new Transport();

        transport.Status.Should().Be(ETransportStatus.Submitted);
        transport.WasAccepted.Should().BeFalse();
        transport.RespondedAt.Should().BeNull();
        transport.CancelledByUserId.Should().BeNull();
        transport.CancelledAt.Should().BeNull();
        transport.CancellationReason.Should().BeNull();
        transport.IsLateCancellation.Should().BeFalse();
        transport.NoShowReportedByUserId.Should().BeNull();
        transport.NoShowReportedAt.Should().BeNull();
        transport.NoShowReason.Should().BeNull();
        transport.ReviewRemindersClaimedUntilUtc.Should().BeNull();
        transport.ReviewRemindersProcessedAt.Should().BeNull();
    }

    [Fact]
    public void Accept_FromSubmitted_TransitionsToAccepted_AndSetsWasAcceptedAndRespondedAt()
    {
        var transport = new Transport();
        var localTime = DateTime.SpecifyKind(BaseUtc, DateTimeKind.Unspecified);

        transport.Accept(localTime);

        transport.Status.Should().Be(ETransportStatus.Accepted);
        transport.WasAccepted.Should().BeTrue();
        transport.RespondedAt.Should().Be(BaseUtc);
        transport.RespondedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void ConfirmInstantBooking_FromSubmitted_TransitionsToAccepted_WithWasAcceptedAndNullRespondedAt()
    {
        var transport = new Transport();

        transport.ConfirmInstantBooking();

        transport.Status.Should().Be(ETransportStatus.Accepted);
        transport.WasAccepted.Should().BeTrue();
        transport.RespondedAt.Should().BeNull();
    }

    [Fact]
    public void Decline_FromSubmitted_TransitionsToDenied_WithWasAcceptedFalse()
    {
        var transport = new Transport();

        transport.Decline(BaseUtc);

        transport.Status.Should().Be(ETransportStatus.Denied);
        transport.WasAccepted.Should().BeFalse();
        transport.RespondedAt.Should().Be(BaseUtc);
    }

    [Fact]
    public void Cancel_FromSubmitted_SetsCancelled_AndKeepsWasAcceptedFalse()
    {
        var transport = new Transport();
        var userId = Guid.NewGuid();

        transport.Cancel("  Changed plans  ", userId, BaseUtc, isLateCancellation: false);

        transport.Status.Should().Be(ETransportStatus.Cancelled);
        transport.WasAccepted.Should().BeFalse();
        transport.CancellationReason.Should().Be("Changed plans");
        transport.CancelledByUserId.Should().Be(userId);
        transport.CancelledAt.Should().Be(BaseUtc);
        transport.IsLateCancellation.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cancel_FromAccepted_SetsCancelled_AndPreservesWasAcceptedTrue(bool isLate)
    {
        var transport = CreateInStatus(ETransportStatus.Accepted);
        var userId = Guid.NewGuid();

        transport.Cancel("Emergency", userId, BaseUtc.AddHours(1), isLate);

        transport.Status.Should().Be(ETransportStatus.Cancelled);
        transport.WasAccepted.Should().BeTrue();
        transport.CancellationReason.Should().Be("Emergency");
        transport.CancelledByUserId.Should().Be(userId);
        transport.CancelledAt.Should().Be(BaseUtc.AddHours(1));
        transport.IsLateCancellation.Should().Be(isLate);
    }

    [Fact]
    public void Cancel_CascadeWithoutActor_AllowsNullCancelledByAndCancelledAt()
    {
        var transport = CreateInStatus(ETransportStatus.Accepted);

        transport.Cancel("Listing deleted");

        transport.Status.Should().Be(ETransportStatus.Cancelled);
        transport.WasAccepted.Should().BeTrue();
        transport.CancellationReason.Should().Be("Listing deleted");
        transport.CancelledByUserId.Should().BeNull();
        transport.CancelledAt.Should().BeNull();
        transport.IsLateCancellation.Should().BeFalse();
    }

    [Fact]
    public void Cancel_WithInvalidArgumentsOrSubmittedLateFlag_Throws()
    {
        var submitted = new Transport();
        var actLateSubmitted = () => submitted.Cancel("Late", Guid.NewGuid(), BaseUtc, isLateCancellation: true);
        actLateSubmitted.Should().Throw<InvalidOperationException>();

        var actEmptyActor = () => submitted.Cancel("Reason", Guid.Empty, BaseUtc);
        actEmptyActor.Should().Throw<ArgumentException>();

        var actMismatchedActor = () => submitted.Cancel("Reason", Guid.NewGuid(), null);
        actMismatchedActor.Should().Throw<ArgumentException>();

        var actMismatchedTime = () => submitted.Cancel("Reason", null, BaseUtc);
        actMismatchedTime.Should().Throw<ArgumentException>();

        var actTooLong = () => submitted.Cancel(new string('x', Transport.MaxReasonLength + 1));
        actTooLong.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Complete_FromAccepted_TransitionsToCompleted_AndSetsOptionalClaimLease()
    {
        var transport = CreateInStatus(ETransportStatus.Accepted);
        var leaseUntil = BaseUtc.AddMinutes(5);

        transport.Complete(leaseUntil);

        transport.Status.Should().Be(ETransportStatus.Completed);
        transport.WasAccepted.Should().BeTrue();
        transport.ReviewRemindersClaimedUntilUtc.Should().Be(leaseUntil);
    }

    [Fact]
    public void ReportNoShow_FromAccepted_TransitionsToNoShow_AndRecordsMetadata()
    {
        var transport = CreateInStatus(ETransportStatus.Accepted);
        var reporterId = Guid.NewGuid();

        transport.ReportNoShow(reporterId, BaseUtc.AddMinutes(20), "  Driver never showed up  ");

        transport.Status.Should().Be(ETransportStatus.NoShow);
        transport.WasAccepted.Should().BeTrue();
        transport.NoShowReportedByUserId.Should().Be(reporterId);
        transport.NoShowReportedAt.Should().Be(BaseUtc.AddMinutes(20));
        transport.NoShowReason.Should().Be("Driver never showed up");
    }

    [Fact]
    public void ReportNoShow_WithInvalidInputs_ThrowsArgumentException()
    {
        var transport = CreateInStatus(ETransportStatus.Accepted);

        var actEmptyUser = () => transport.ReportNoShow(Guid.Empty, BaseUtc);
        actEmptyUser.Should().Throw<ArgumentException>();

        var actTooLongReason = () => transport.ReportNoShow(Guid.NewGuid(), BaseUtc, new string('a', Transport.MaxReasonLength + 1));
        actTooLongReason.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void RestoreCompletedFromNoShow_FromNoShow_TransitionsToCompleted_AndClearsNoShowFields()
    {
        var transport = CreateInStatus(ETransportStatus.NoShow);

        transport.RestoreCompletedFromNoShow();

        transport.Status.Should().Be(ETransportStatus.Completed);
        transport.WasAccepted.Should().BeTrue();
        transport.NoShowReportedByUserId.Should().BeNull();
        transport.NoShowReportedAt.Should().BeNull();
        transport.NoShowReason.Should().BeNull();
    }

    [Fact]
    public void Expire_FromSubmitted_TransitionsToExpired_WithWasAcceptedFalse()
    {
        var transport = new Transport();

        transport.Expire();

        transport.Status.Should().Be(ETransportStatus.Expired);
        transport.WasAccepted.Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(InvalidTransitions))]
    public void InvalidStateTransitions_ThrowInvalidOperationException(
        ETransportStatus initialStatus,
        string actionName)
    {
        var transport = CreateInStatus(initialStatus);

        Action act = actionName switch
        {
            nameof(Transport.ConfirmInstantBooking) => () => transport.ConfirmInstantBooking(),
            nameof(Transport.Accept) => () => transport.Accept(BaseUtc),
            nameof(Transport.Decline) => () => transport.Decline(BaseUtc),
            nameof(Transport.Cancel) => () => transport.Cancel("reason", Guid.NewGuid(), BaseUtc),
            nameof(Transport.Complete) => () => transport.Complete(),
            nameof(Transport.ReportNoShow) => () => transport.ReportNoShow(Guid.NewGuid(), BaseUtc, "reason"),
            nameof(Transport.RestoreCompletedFromNoShow) => () => transport.RestoreCompletedFromNoShow(),
            nameof(Transport.Expire) => () => transport.Expire(),
            _ => throw new ArgumentOutOfRangeException(nameof(actionName))
        };

        act.Should().Throw<InvalidOperationException>();
        transport.Status.Should().Be(initialStatus);
    }

    public static IEnumerable<object[]> InvalidTransitions()
    {
        var allStatuses = Enum.GetValues<ETransportStatus>();
        var validByAction = new Dictionary<string, ETransportStatus[]>
        {
            [nameof(Transport.ConfirmInstantBooking)] = [ETransportStatus.Submitted],
            [nameof(Transport.Accept)] = [ETransportStatus.Submitted],
            [nameof(Transport.Decline)] = [ETransportStatus.Submitted],
            [nameof(Transport.Cancel)] = [ETransportStatus.Submitted, ETransportStatus.Accepted],
            [nameof(Transport.Complete)] = [ETransportStatus.Accepted],
            [nameof(Transport.ReportNoShow)] = [ETransportStatus.Accepted],
            [nameof(Transport.RestoreCompletedFromNoShow)] = [ETransportStatus.NoShow],
            [nameof(Transport.Expire)] = [ETransportStatus.Submitted]
        };

        foreach (var (action, allowed) in validByAction)
        {
            foreach (var status in allStatuses.Except(allowed))
            {
                yield return [status, action];
            }
        }
    }

    [Fact]
    public void DeletedTransport_RejectsAllStateTransitions()
    {
        var submittedDeleted = new Transport();
        submittedDeleted.SoftDelete(BaseUtc);

        ((Action)(() => submittedDeleted.Accept(BaseUtc))).Should().Throw<InvalidOperationException>();
        ((Action)(() => submittedDeleted.ConfirmInstantBooking())).Should().Throw<InvalidOperationException>();
        ((Action)(() => submittedDeleted.Decline(BaseUtc))).Should().Throw<InvalidOperationException>();
        ((Action)(() => submittedDeleted.Cancel())).Should().Throw<InvalidOperationException>();
        ((Action)(() => submittedDeleted.Expire())).Should().Throw<InvalidOperationException>();

        var acceptedDeleted = CreateInStatus(ETransportStatus.Accepted);
        acceptedDeleted.SoftDelete(BaseUtc);
        ((Action)(() => acceptedDeleted.Complete())).Should().Throw<InvalidOperationException>();
        ((Action)(() => acceptedDeleted.ReportNoShow(Guid.NewGuid(), BaseUtc))).Should().Throw<InvalidOperationException>();

        var noShowDeleted = CreateInStatus(ETransportStatus.NoShow);
        noShowDeleted.SoftDelete(BaseUtc);
        ((Action)(() => noShowDeleted.RestoreCompletedFromNoShow())).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ReviewReminderLifecycleMethods_EnforceCompletionAndLeaseRules()
    {
        var submitted = new Transport();
        submitted.TryClaimReviewReminders(BaseUtc, BaseUtc.AddMinutes(5)).Should().BeFalse();
        ((Action)(() => submitted.MarkReviewRemindersProcessed(BaseUtc))).Should().Throw<InvalidOperationException>();

        var completed = CreateInStatus(ETransportStatus.Completed);
        completed.TryClaimReviewReminders(BaseUtc, BaseUtc.AddMinutes(5)).Should().BeTrue();
        completed.ReviewRemindersClaimedUntilUtc.Should().Be(BaseUtc.AddMinutes(5));

        // Active lease blocks second claim
        completed.TryClaimReviewReminders(BaseUtc.AddMinutes(2), BaseUtc.AddMinutes(7)).Should().BeFalse();

        // Release clears claim
        completed.ReleaseReviewRemindersClaim();
        completed.ReviewRemindersClaimedUntilUtc.Should().BeNull();

        // Reclaim and mark processed
        completed.TryClaimReviewReminders(BaseUtc.AddMinutes(2), BaseUtc.AddMinutes(7)).Should().BeTrue();
        completed.MarkReviewRemindersProcessed(BaseUtc.AddMinutes(3));
        completed.ReviewRemindersProcessedAt.Should().Be(BaseUtc.AddMinutes(3));
        completed.ReviewRemindersClaimedUntilUtc.Should().BeNull();

        // Cannot claim again once processed
        completed.TryClaimReviewReminders(BaseUtc.AddMinutes(10), BaseUtc.AddMinutes(15)).Should().BeFalse();
    }

    [Fact]
    public void DomainEntity_SoftDelete_SetsFlagAndUtcTimestampIdempotently()
    {
        var entity = new Transport();
        var firstDelete = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Unspecified);
        var secondDelete = new DateTime(2026, 12, 14, 13, 0, 0, DateTimeKind.Utc);

        entity.IsDeleted.Should().BeFalse();
        entity.DeletedAt.Should().BeNull();

        entity.SoftDelete(firstDelete);
        entity.IsDeleted.Should().BeTrue();
        entity.DeletedAt.Should().Be(DateTime.SpecifyKind(firstDelete, DateTimeKind.Utc));
        entity.DeletedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);

        entity.SoftDelete(secondDelete);
        entity.DeletedAt.Should().Be(DateTime.SpecifyKind(firstDelete, DateTimeKind.Utc));
    }

    private static Transport CreateInStatus(ETransportStatus status)
    {
        var transport = new Transport();
        switch (status)
        {
            case ETransportStatus.Submitted:
                break;
            case ETransportStatus.Accepted:
                transport.Accept(BaseUtc);
                break;
            case ETransportStatus.Denied:
                transport.Decline(BaseUtc);
                break;
            case ETransportStatus.Cancelled:
                transport.Cancel("Cancelled", Guid.NewGuid(), BaseUtc);
                break;
            case ETransportStatus.Completed:
                transport.Accept(BaseUtc);
                transport.Complete();
                break;
            case ETransportStatus.NoShow:
                transport.Accept(BaseUtc);
                transport.ReportNoShow(Guid.NewGuid(), BaseUtc, "No show");
                break;
            case ETransportStatus.Expired:
                transport.Expire();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status));
        }

        return transport;
    }
}