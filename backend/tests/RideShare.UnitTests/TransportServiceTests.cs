using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.ValueObjects;
using Xunit;

namespace RideShare.UnitTests;

public class TransportServiceTests
{
    [Fact]
    public async Task DeclineAsync_WhenLockedReloadShowsCancelled_ReturnsConflictWithoutTransitionOrNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.OnLockAction = t => t.Cancel("Concurrent cancel");

        var result = await harness.Service.DeclineAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_WhenLockedReloadShowsDenied_ReturnsConflictWithoutTransitionOrNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.OnLockAction = t => t.Decline(DateTime.UtcNow);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Changed mind" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task AcceptAsync_WhenConditionalTransitionReturnsFalse_ReturnsConflictWithoutNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.UnitOfWork.TransportRepo.RejectTransition = true;

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task DeclineAsync_WhenConditionalTransitionReturnsFalse_ReturnsConflictWithoutNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.UnitOfWork.TransportRepo.RejectTransition = true;

        var result = await harness.Service.DeclineAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_WhenConditionalTransitionReturnsFalse_ReturnsConflictWithoutNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Accepted);
        harness.UnitOfWork.TransportRepo.RejectTransition = true;

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Too late" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_WhenSubmittedAndLockSucceeds_TransitionsInTransactionAndNotifiesOtherParticipant()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "  Flight delayed  " },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Cancelled");
        result.Data.CancellationReason.Should().Be("Flight delayed");
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(1);
        harness.Notifications.LastRecipientId.Should().Be(harness.DriverId);
    }

    [Fact]
    public async Task AcceptAsync_WhenAlreadyAccepted_ReturnsConflictWithAlreadyAcceptedCode()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Accepted);

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be("already_accepted");
        result.ErrorMessage.Should().Be("Transport match is already accepted.");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task DeclineAsync_WhenAlreadyDeclined_ReturnsConflictWithAlreadyDeclinedCode()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Denied);

        var result = await harness.Service.DeclineAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be("already_declined");
        result.ErrorMessage.Should().Be("Transport match is already declined.");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_WhenAlreadyCancelled_ReturnsConflictWithAlreadyCancelledCode()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Cancelled);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Retry" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be("already_cancelled");
        result.ErrorMessage.Should().Be("Transport match is already cancelled.");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CompleteAsync_WhenAcceptedAndStartAtPassed_TransitionsBroadcastsAndSendsReviewReminders()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Accepted, DateTime.UtcNow.AddHours(-1));

        var result = await harness.Service.CompleteAsync(harness.Transport.Id, harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Completed");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.ManyBatches.Should().ContainSingle(b => b.Type == ENotificationType.ReviewReminder);
        harness.Notifications.ManyBatches[0].Recipients.Select(r => r.RecipientUserId)
            .Should().BeEquivalentTo([harness.PassengerId, harness.DriverId]);
        harness.Realtime.StatusEvents.Should().ContainSingle(e => e.Event.Status == "Completed");
    }

    [Fact]
    public async Task CompleteAsync_BeforeStartAt_OrAlreadyCompleted_OrBystander_ReturnsExpectedError()
    {
        var futureHarness = CreateOfferMatchHarness(ETransportStatus.Accepted, DateTime.UtcNow.AddHours(2));
        var earlyResult = await futureHarness.Service.CompleteAsync(futureHarness.Transport.Id, futureHarness.DriverId);
        earlyResult.Outcome.Should().Be(ServiceOutcome.Conflict);

        var bystanderResult = await futureHarness.Service.CompleteAsync(futureHarness.Transport.Id, Guid.NewGuid());
        bystanderResult.Outcome.Should().Be(ServiceOutcome.Forbidden);

        var completedHarness = CreateOfferMatchHarness(ETransportStatus.Completed, DateTime.UtcNow.AddHours(-1));
        var dupResult = await completedHarness.Service.CompleteAsync(completedHarness.Transport.Id, completedHarness.PassengerId);
        dupResult.Outcome.Should().Be(ServiceOutcome.Conflict);
        dupResult.ErrorCode.Should().Be("already_completed");
    }

    [Fact]
    public async Task CompleteAsync_WhenReminderSendFails_ReleasesClaimAndClearsChangeTracker_AllowingRetrySweep()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(-1),
            isNeedAd: false,
            timeProvider: timeProvider);
        harness.Notifications.ThrowOnNotifyManyOnce = true;

        var result = await harness.Service.CompleteAsync(harness.Transport.Id, harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Completed");
        harness.UnitOfWork.ClearChangeTrackerCalls.Should().Be(1);
        harness.Transport.ReviewRemindersProcessedAt.Should().BeNull();
        harness.Transport.ReviewRemindersClaimedUntilUtc.Should().BeNull();
        harness.Notifications.ManyBatches.Should().BeEmpty();

        var retryService = new RideCompletionService(
            harness.UnitOfWork,
            harness.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RideCompletionService>.Instance);

        await retryService.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, fixedNow.UtcDateTime.AddSeconds(5));

        harness.Transport.ReviewRemindersProcessedAt.Should().NotBeNull();
        harness.Transport.ReviewRemindersClaimedUntilUtc.Should().BeNull();
        harness.Notifications.ManyBatches.Should().ContainSingle(b => b.Type == ENotificationType.ReviewReminder);
        harness.Notifications.ManyBatches[0].Recipients.Select(r => r.RecipientUserId)
            .Should().BeEquivalentTo([harness.PassengerId, harness.DriverId]);
    }

    [Fact]
    public async Task CompleteAsync_AndConcurrentRetryPendingReviewReminders_EmitAtMostOneReminderPerParticipant()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(-1),
            isNeedAd: false,
            timeProvider: timeProvider);

        var sendEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Notifications.OnNotifyManyAsync = async () =>
        {
            sendEntered.TrySetResult();
            await releaseSend.Task;
        };

        var retryService = new RideCompletionService(
            harness.UnitOfWork,
            harness.Notifications,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RideCompletionService>.Instance);

        var completeTask = harness.Service.CompleteAsync(harness.Transport.Id, harness.PassengerId);
        await sendEntered.Task;

        // Overlap RetryPendingReviewRemindersAsync while CompleteAsync is mid-reminder delivery
        await retryService.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, fixedNow.UtcDateTime.AddSeconds(1));

        releaseSend.SetResult();
        var completeResult = await completeTask;

        completeResult.Outcome.Should().Be(ServiceOutcome.Success);
        harness.Transport.ReviewRemindersProcessedAt.Should().NotBeNull();
        harness.Transport.ReviewRemindersClaimedUntilUtc.Should().BeNull();
        harness.Notifications.ManyBatches.Should().ContainSingle(b => b.Type == ENotificationType.ReviewReminder);
        harness.Notifications.ManyBatches[0].Recipients.Select(r => r.RecipientUserId)
            .Should().BeEquivalentTo([harness.PassengerId, harness.DriverId]);
    }

    [Fact]
    public async Task ReportNoShowAsync_WithinWindow_TransitionsCreatesReportAndNotifiesCounterpart()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Accepted, DateTime.UtcNow.AddHours(-3));

        var result = await harness.Service.ReportNoShowAsync(
            harness.Transport.Id,
            new ReportNoShowRequest { Reason = "  Driver did not arrive  " },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("NoShow");
        result.Data.NoShowReason.Should().Be("Driver did not arrive");
        harness.Transport.NoShowReportedByUserId.Should().Be(harness.PassengerId);
        harness.UnitOfWork.ReportRepo.Added.Should().ContainSingle(r =>
            r.ReporterId == harness.PassengerId
            && r.TargetUserId == harness.DriverId
            && r.Status == EReportStatus.Open);
        harness.Notifications.SentCalls.Should().Be(1);
        harness.Notifications.LastRecipientId.Should().Be(harness.DriverId);
        harness.Realtime.StatusEvents.Should().ContainSingle(e => e.Event.Status == "NoShow");
    }

    [Fact]
    public async Task ReportNoShowAsync_OutsideWindow_OrAlreadyNoShow_ReturnsConflict()
    {
        var beforeStart = CreateOfferMatchHarness(ETransportStatus.Accepted, DateTime.UtcNow.AddHours(1));
        (await beforeStart.Service.ReportNoShowAsync(beforeStart.Transport.Id, null, beforeStart.PassengerId))
            .Outcome.Should().Be(ServiceOutcome.Conflict);

        var afterWindow = CreateOfferMatchHarness(ETransportStatus.Accepted, DateTime.UtcNow.AddHours(-25));
        (await afterWindow.Service.ReportNoShowAsync(afterWindow.Transport.Id, null, afterWindow.PassengerId))
            .Outcome.Should().Be(ServiceOutcome.Conflict);

        var alreadyNoShow = CreateOfferMatchHarness(ETransportStatus.NoShow, DateTime.UtcNow.AddHours(-2));
        var dupResult = await alreadyNoShow.Service.ReportNoShowAsync(alreadyNoShow.Transport.Id, null, alreadyNoShow.DriverId);
        dupResult.Outcome.Should().Be(ServiceOutcome.Conflict);
        dupResult.ErrorCode.Should().Be("already_no_show");

        var completed = CreateOfferMatchHarness(ETransportStatus.Completed, DateTime.UtcNow.AddHours(-2));
        var completedResult = await completed.Service.ReportNoShowAsync(completed.Transport.Id, null, completed.PassengerId);
        completedResult.Outcome.Should().Be(ServiceOutcome.Conflict);
    }

    [Fact]
    public async Task DisputeNoShowAsync_EnforcesParticipantWindowAndDuplicateRules()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var harness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(-2),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));

        var reportResult = await harness.Service.ReportNoShowAsync(
            harness.Transport.Id,
            new ReportNoShowRequest { Reason = "Did not arrive" },
            harness.PassengerId);
        reportResult.Outcome.Should().Be(ServiceOutcome.Success);

        // Reporter cannot dispute their own no-show report -> Forbidden
        var selfDispute = await harness.Service.DisputeNoShowAsync(
            harness.Transport.Id,
            new DisputeNoShowRequest { Reason = "Testing" },
            harness.PassengerId);
        selfDispute.Outcome.Should().Be(ServiceOutcome.Forbidden);

        // Reported driver disputes within 48h -> Success, notifies reporter
        var disputeResult = await harness.Service.DisputeNoShowAsync(
            harness.Transport.Id,
            new DisputeNoShowRequest { Reason = "  I waited at the agreed pickup stop  " },
            harness.DriverId);
        disputeResult.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.ReportRepo.Added.Should().ContainSingle(r =>
            r.TransportId == harness.Transport.Id
            && r.DisputedByUserId == harness.DriverId
            && r.DisputeReason == "I waited at the agreed pickup stop"
            && r.DisputedAt.HasValue);

        // Duplicate dispute -> Conflict
        var dupDispute = await harness.Service.DisputeNoShowAsync(
            harness.Transport.Id,
            new DisputeNoShowRequest { Reason = "Second attempt" },
            harness.DriverId);
        dupDispute.Outcome.Should().Be(ServiceOutcome.Conflict);

        // Expired 48h window -> Conflict
        var expiredHarness = CreateMatchHarness(
            ETransportStatus.NoShow,
            startAt: fixedNow.UtcDateTime.AddHours(-60),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow),
            noShowReportedAtUtc: fixedNow.UtcDateTime.AddHours(-49));
        var expiredDispute = await expiredHarness.Service.DisputeNoShowAsync(
            expiredHarness.Transport.Id,
            new DisputeNoShowRequest { Reason = "Too late" },
            expiredHarness.DriverId);
        expiredDispute.Outcome.Should().Be(ServiceOutcome.Conflict);
    }

    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(1, 2, true)]
    [InlineData(1, 3, false)]
    [InlineData(0, 4, false)]
    [InlineData(2, 0, false)]
    public async Task DisputeNoShowAsync_ClearsCooldownOnlyWhenBothNoShowsAndLateCancellationsAreBelowThresholds(
        int remainingConfirmedNoShows,
        int rollingLateCancellations,
        bool expectCooldownCleared)
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var activeCooldown = fixedNow.UtcDateTime.AddDays(5);
        var harness = CreateMatchHarness(
            ETransportStatus.NoShow,
            startAt: fixedNow.UtcDateTime.AddHours(-2),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow),
            noShowReportedAtUtc: fixedNow.UtcDateTime.AddHours(-1));
        harness.UnitOfWork.UserRepo.Cooldowns[harness.DriverId] = activeCooldown;
        harness.UnitOfWork.TransportRepo.ConfirmedNoShowCountInWindow = remainingConfirmedNoShows;
        harness.UnitOfWork.TransportRepo.LateCancellationCountInWindow = rollingLateCancellations;

        var result = await harness.Service.DisputeNoShowAsync(
            harness.Transport.Id,
            new DisputeNoShowRequest { Reason = "I arrived on time" },
            harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.TransportRepo.LastNoShowWindowStartUtc.Should()
            .Be(fixedNow.UtcDateTime - RideShare.Application.Helpers.NoShowPolicyHelper.RollingWindow);
        if (remainingConfirmedNoShows < RideShare.Application.Helpers.NoShowPolicyHelper.CooldownThreshold)
        {
            harness.UnitOfWork.TransportRepo.LastLateCancelWindowStartUtc.Should()
                .Be(fixedNow.UtcDateTime - RideShare.Application.Helpers.NoShowPolicyHelper.RollingWindow);
        }

        if (expectCooldownCleared)
        {
            harness.UnitOfWork.UserRepo.Cooldowns[harness.DriverId].Should().BeNull();
        }
        else
        {
            harness.UnitOfWork.UserRepo.Cooldowns[harness.DriverId].Should().Be(activeCooldown);
        }
    }

    [Fact]
    public async Task DecisionAndNoShowMutations_WhenNotificationOrRealtimeThrowsPostCommit_StillReturnSuccess()
    {
        var acceptHarness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        acceptHarness.Notifications.ThrowOnNotify = true;
        acceptHarness.Realtime.ThrowOnBroadcast = true;
        var acceptResult = await acceptHarness.Service.AcceptAsync(acceptHarness.Transport.Id, acceptHarness.DriverId);
        acceptResult.Outcome.Should().Be(ServiceOutcome.Success);
        acceptResult.Data!.Status.Should().Be("Accepted");
        acceptHarness.UnitOfWork.ClearChangeTrackerCalls.Should().Be(1);

        var declineHarness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        declineHarness.Notifications.ThrowOnNotify = true;
        declineHarness.Realtime.ThrowOnBroadcast = true;
        var declineResult = await declineHarness.Service.DeclineAsync(declineHarness.Transport.Id, declineHarness.DriverId);
        declineResult.Outcome.Should().Be(ServiceOutcome.Success);
        declineResult.Data!.Status.Should().Be("Denied");
        declineHarness.UnitOfWork.ClearChangeTrackerCalls.Should().Be(1);

        var cancelHarness = CreateOfferMatchHarness(ETransportStatus.Accepted);
        cancelHarness.Notifications.ThrowOnNotify = true;
        cancelHarness.Realtime.ThrowOnBroadcast = true;
        var cancelResult = await cancelHarness.Service.CancelAsync(
            cancelHarness.Transport.Id,
            new CancelTransportRequest { Reason = "Schedule change" },
            cancelHarness.PassengerId);
        cancelResult.Outcome.Should().Be(ServiceOutcome.Success);
        cancelResult.Data!.Status.Should().Be("Cancelled");
        cancelHarness.UnitOfWork.ClearChangeTrackerCalls.Should().Be(1);

        var noShowHarness = CreateOfferMatchHarness(ETransportStatus.Accepted, DateTime.UtcNow.AddHours(-2));
        noShowHarness.Notifications.ThrowOnNotify = true;
        noShowHarness.Realtime.ThrowOnBroadcast = true;
        var noShowResult = await noShowHarness.Service.ReportNoShowAsync(
            noShowHarness.Transport.Id,
            new ReportNoShowRequest { Reason = "Did not show" },
            noShowHarness.PassengerId);
        noShowResult.Outcome.Should().Be(ServiceOutcome.Success);
        noShowResult.Data!.Status.Should().Be("NoShow");
        noShowHarness.UnitOfWork.ClearChangeTrackerCalls.Should().Be(1);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, -1)]
    [InlineData(true, 0)]
    [InlineData(true, -1)]
    public async Task AcceptAsync_AtOrAfterStartAt_ReturnsConflictInsideLockedTransaction(bool isNeedAd, int offsetSecondsFromNow)
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(now);
        var startAt = now.UtcDateTime.AddSeconds(offsetSecondsFromNow);
        var harness = CreateMatchHarness(ETransportStatus.Submitted, startAt, isNeedAd, timeProvider);
        var deciderId = isNeedAd ? harness.PassengerId : harness.DriverId;

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, deciderId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Be("Cannot accept a match after the scheduled departure time.");
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
        harness.Realtime.StatusEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptAsync_BeforeStartAt_Succeeds(bool isNeedAd)
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(now);
        var startAt = now.UtcDateTime.AddSeconds(1);
        var harness = CreateMatchHarness(ETransportStatus.Submitted, startAt, isNeedAd, timeProvider);
        var deciderId = isNeedAd ? harness.PassengerId : harness.DriverId;

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, deciderId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Accepted");
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptAsync_WhenLockedReloadMovesStartAtToPast_ReturnsConflictInsideLockedTransaction(bool isNeedAd)
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(now);
        var harness = CreateMatchHarness(ETransportStatus.Submitted, now.UtcDateTime.AddHours(1), isNeedAd, timeProvider);
        harness.OnLockAction = t =>
        {
            if (isNeedAd)
            {
                t.TransportNeed!.StartAt = now.UtcDateTime;
            }
            else
            {
                t.TransportOffer!.StartAt = now.UtcDateTime;
            }
        };
        var deciderId = isNeedAd ? harness.PassengerId : harness.DriverId;

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, deciderId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Be("Cannot accept a match after the scheduled departure time.");
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Theory]
    [InlineData(false, 0, true)]
    [InlineData(false, 0, false)]
    [InlineData(false, -7200, true)]
    [InlineData(false, -7200, false)]
    [InlineData(true, 0, true)]
    [InlineData(true, -7200, false)]
    public async Task CancelAsync_AcceptedAtOrAfterStartAt_ReturnsConflictWithoutTransitionOrNotification(
        bool isNeedAd,
        int offsetSecondsFromNow,
        bool actAsSubmitter)
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(now);
        var startAt = now.UtcDateTime.AddSeconds(offsetSecondsFromNow);
        var harness = CreateMatchHarness(ETransportStatus.Accepted, startAt, isNeedAd, timeProvider);
        var actingUserId = actAsSubmitter
            ? harness.Transport.UserId
            : (isNeedAd ? harness.PassengerId : harness.DriverId);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Trying to evade no-show" },
            actingUserId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Be("Cannot cancel an accepted match after the scheduled departure time.");
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
        harness.Realtime.StatusEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task CancelAsync_AcceptedWhenLockedReloadMovesStartAtToPast_ReturnsConflict()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(now);
        var harness = CreateMatchHarness(ETransportStatus.Accepted, now.UtcDateTime.AddMinutes(30), isNeedAd: false, timeProvider);
        harness.OnLockAction = t => t.TransportOffer!.StartAt = now.UtcDateTime.AddSeconds(-1);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Race" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task CancelAsync_AcceptedBeforeStartAt_Succeeds()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(now);
        var harness = CreateMatchHarness(ETransportStatus.Accepted, now.UtcDateTime.AddSeconds(1), isNeedAd: false, timeProvider);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Changed plans before departure" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Cancelled");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-300)]
    public async Task CancelAsync_SubmittedAtOrAfterStartAt_StillSucceeds(int offsetSecondsFromNow)
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(now);
        var startAt = now.UtcDateTime.AddSeconds(offsetSecondsFromNow);
        var harness = CreateMatchHarness(ETransportStatus.Submitted, startAt, isNeedAd: false, timeProvider);

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Withdrawing pending request" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Cancelled");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(1);
    }

    [Fact]
    public async Task GetByIdAsync_WhenMatchMissing_ReturnsNotFound()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);

        var result = await harness.QueryService.GetByIdAsync(Guid.NewGuid(), harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.NotFound);
    }

    [Fact]
    public async Task GetByIdAsync_WhenViewerIsNotParticipant_ReturnsForbidden()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Accepted);

        var result = await harness.QueryService.GetByIdAsync(harness.Transport.Id, Guid.NewGuid());

        result.Outcome.Should().Be(ServiceOutcome.Forbidden);
    }

    [Fact]
    public async Task GetByIdAsync_WhenViewerIsParticipantAndAdDeleted_ReturnsMatch()
    {
        var harness = CreateMatchHarness(
            ETransportStatus.Cancelled,
            startAt: null,
            isNeedAd: false,
            timeProvider: null,
            cancellationReason: "Listing was deleted by owner.");
        harness.Transport.TransportOffer!.SoftDelete(DateTime.UtcNow);

        var result = await harness.QueryService.GetByIdAsync(harness.Transport.Id, harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Id.Should().Be(harness.Transport.Id);
        result.Data.Status.Should().Be("Cancelled");
        result.Data.CancellationReason.Should().Be("Listing was deleted by owner.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AcceptAsync_WhenBilateralBlockExists_ReturnsForbiddenWithoutTransitioning(bool submitterBlockedDecider)
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        if (submitterBlockedDecider)
        {
            harness.UnitOfWork.UserBlockRepo.AddBlock(harness.PassengerId, harness.DriverId);
        }
        else
        {
            harness.UnitOfWork.UserBlockRepo.AddBlock(harness.DriverId, harness.PassengerId);
        }

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Forbidden);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptAsync_WhenSubmitterIsInactive_ReturnsConflictWithoutTransitionOrNotification(bool isNeedAd)
    {
        var harness = CreateMatchHarness(ETransportStatus.Submitted, startAt: null, isNeedAd: isNeedAd, timeProvider: null);
        var deciderId = isNeedAd ? harness.PassengerId : harness.DriverId;
        var submitterId = isNeedAd ? harness.DriverId : harness.PassengerId;
        harness.UnitOfWork.UserRepo.InactiveUserIds.Add(submitterId);

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, deciderId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
        harness.Realtime.StatusEvents.Should().BeEmpty();
    }

    private static TestHarness CreateOfferMatchHarness(ETransportStatus initialStatus, DateTime? startAt = null) =>
        CreateMatchHarness(initialStatus, startAt, isNeedAd: false, timeProvider: null);

    [Fact]
    public async Task AcceptAndDecline_SetRespondedAt_AndAcceptSetsWasAccepted()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var acceptHarness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddDays(2),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));

        var acceptResult = await acceptHarness.Service.AcceptAsync(
            acceptHarness.Transport.Id,
            acceptHarness.DriverId);

        acceptResult.Outcome.Should().Be(ServiceOutcome.Success);
        acceptHarness.Transport.Status.Should().Be(ETransportStatus.Accepted);
        acceptHarness.Transport.RespondedAt.Should().Be(fixedNow.UtcDateTime);
        acceptHarness.Transport.WasAccepted.Should().BeTrue();

        var declineHarness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddDays(2),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));

        var declineResult = await declineHarness.Service.DeclineAsync(
            declineHarness.Transport.Id,
            declineHarness.DriverId);

        declineResult.Outcome.Should().Be(ServiceOutcome.Success);
        declineHarness.Transport.Status.Should().Be(ETransportStatus.Denied);
        declineHarness.Transport.RespondedAt.Should().Be(fixedNow.UtcDateTime);
        declineHarness.Transport.WasAccepted.Should().BeFalse();
    }

    [Fact]
    public async Task CancelAsync_TracksAttributionAndLateCancellationOnlyForAcceptedMatchesWithin24Hours()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        // Accepted match departing in 6 hours -> Late cancellation
        var lateHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));

        var lateResult = await lateHarness.Service.CancelAsync(
            lateHarness.Transport.Id,
            new CancelTransportRequest { Reason = "Emergency" },
            lateHarness.PassengerId);

        lateResult.Outcome.Should().Be(ServiceOutcome.Success);
        lateHarness.Transport.Status.Should().Be(ETransportStatus.Cancelled);
        lateHarness.Transport.CancelledByUserId.Should().Be(lateHarness.PassengerId);
        lateHarness.Transport.CancelledAt.Should().Be(fixedNow.UtcDateTime);
        lateHarness.Transport.IsLateCancellation.Should().BeTrue();
        lateHarness.Transport.WasAccepted.Should().BeTrue();

        // Accepted match departing in exactly 24 hours -> Not late
        var boundaryHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(24),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));

        var boundaryResult = await boundaryHarness.Service.CancelAsync(
            boundaryHarness.Transport.Id,
            null,
            boundaryHarness.DriverId);

        boundaryResult.Outcome.Should().Be(ServiceOutcome.Success);
        boundaryHarness.Transport.CancelledByUserId.Should().Be(boundaryHarness.DriverId);
        boundaryHarness.Transport.CancelledAt.Should().Be(fixedNow.UtcDateTime);
        boundaryHarness.Transport.IsLateCancellation.Should().BeFalse();
        boundaryHarness.Transport.WasAccepted.Should().BeTrue();

        // Submitted (never accepted) match departing in 2 hours -> Not late and WasAccepted stays false
        var submittedHarness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(2),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));

        var submittedResult = await submittedHarness.Service.CancelAsync(
            submittedHarness.Transport.Id,
            null,
            submittedHarness.PassengerId);

        submittedResult.Outcome.Should().Be(ServiceOutcome.Success);
        submittedHarness.Transport.CancelledByUserId.Should().Be(submittedHarness.PassengerId);
        submittedHarness.Transport.CancelledAt.Should().Be(fixedNow.UtcDateTime);
        submittedHarness.Transport.IsLateCancellation.Should().BeFalse();
        submittedHarness.Transport.WasAccepted.Should().BeFalse();
    }

    [Fact]
    public async Task CancelAsync_WhenRollingLateCancellationThresholdReached_SetsCooldownAndNotifiesActingUser()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var harness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));
        harness.UnitOfWork.TransportRepo.LateCancellationCountInWindow =
            RideShare.Application.Helpers.NoShowPolicyHelper.LateCancellationCooldownThreshold;

        var result = await harness.Service.CancelAsync(
            harness.Transport.Id,
            new CancelTransportRequest { Reason = "Emergency" },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.TransportRepo.LastLateCancelWindowStartUtc.Should()
            .Be(fixedNow.UtcDateTime - RideShare.Application.Helpers.NoShowPolicyHelper.RollingWindow);
        harness.UnitOfWork.UserRepo.Cooldowns.Should().ContainKey(harness.PassengerId);
        var expectedCooldown = fixedNow.UtcDateTime + RideShare.Application.Helpers.NoShowPolicyHelper.CooldownDuration;
        harness.UnitOfWork.UserRepo.Cooldowns[harness.PassengerId].Should().Be(expectedCooldown);

        harness.Notifications.TemplatedCalls.Should().ContainSingle(c =>
            c.RecipientUserId == harness.DriverId
            && c.Template.Key == NotificationContentKey.MatchCancelled);
        harness.Notifications.TemplatedCalls.Should().ContainSingle(c =>
            c.RecipientUserId == harness.PassengerId
            && c.Template.Key == NotificationContentKey.LateCancellationCooldownWarning
            && c.LinkUrl == "/profile"
            && c.RelatedTransportId == harness.Transport.Id
            && c.Template.Params["untilUtc"] == $"{expectedCooldown:yyyy-MM-dd HH:mm} UTC");
    }

    [Fact]
    public async Task CancelAsync_BelowThresholdOrNonLateOrAlreadyActiveCooldown_DoesNotSendDuplicateCooldownWarning()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

        // 1. Late cancellation below threshold (2 < 3) -> no cooldown
        var belowHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(4),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));
        belowHarness.UnitOfWork.TransportRepo.LateCancellationCountInWindow =
            RideShare.Application.Helpers.NoShowPolicyHelper.LateCancellationCooldownThreshold - 1;

        (await belowHarness.Service.CancelAsync(belowHarness.Transport.Id, null, belowHarness.PassengerId))
            .Outcome.Should().Be(ServiceOutcome.Success);
        belowHarness.UnitOfWork.UserRepo.Cooldowns.Should().BeEmpty();
        belowHarness.Notifications.TemplatedCalls.Should().NotContain(c =>
            c.Template.Key == NotificationContentKey.LateCancellationCooldownWarning);

        // 2. Early (>=24h) cancellation even when historical count >= 3 -> no cooldown evaluated/applied
        var earlyHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(24),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));
        earlyHarness.UnitOfWork.TransportRepo.LateCancellationCountInWindow =
            RideShare.Application.Helpers.NoShowPolicyHelper.LateCancellationCooldownThreshold;

        (await earlyHarness.Service.CancelAsync(earlyHarness.Transport.Id, null, earlyHarness.DriverId))
            .Outcome.Should().Be(ServiceOutcome.Success);
        earlyHarness.UnitOfWork.UserRepo.Cooldowns.Should().BeEmpty();
        earlyHarness.Notifications.TemplatedCalls.Should().NotContain(c =>
            c.Template.Key == NotificationContentKey.LateCancellationCooldownWarning);

        // 3. Active cooldown already present -> extends cooldown without sending duplicate warning
        var activeHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(2),
            isNeedAd: false,
            timeProvider: new MutableTimeProvider(fixedNow));
        activeHarness.UnitOfWork.TransportRepo.LateCancellationCountInWindow =
            RideShare.Application.Helpers.NoShowPolicyHelper.LateCancellationCooldownThreshold;
        activeHarness.UnitOfWork.UserRepo.Cooldowns[activeHarness.PassengerId] = fixedNow.UtcDateTime.AddDays(3);

        (await activeHarness.Service.CancelAsync(activeHarness.Transport.Id, null, activeHarness.PassengerId))
            .Outcome.Should().Be(ServiceOutcome.Success);
        activeHarness.UnitOfWork.UserRepo.Cooldowns[activeHarness.PassengerId].Should()
            .Be(fixedNow.UtcDateTime + RideShare.Application.Helpers.NoShowPolicyHelper.CooldownDuration);
        activeHarness.Notifications.TemplatedCalls.Should().NotContain(c =>
            c.Template.Key == NotificationContentKey.LateCancellationCooldownWarning);
    }

    [Fact]
    public async Task UpdateRequestAsync_WhenSubmittedAndCapacitySufficient_UpdatesCounterNeedLocksAndNotifiesDriverWithoutCancelling()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: timeProvider);
        harness.Transport.TransportOffer!.AvailableSeatCount = 4;
        harness.UnitOfWork.TransportRepo.AcceptedSegments = [new BookedSegmentInfo(null, null, 1)];

        var result = await harness.MatchingService.UpdateRequestAsync(
            harness.Transport.Id,
            new UpdateTransportRequest
            {
                PersonCount = 3,
                Price = 42m,
                Description = "  Pickup by bus stop  "
            },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Id.Should().Be(harness.Transport.Id);
        result.Data.Status.Should().Be("Submitted");
        result.Data.PersonCount.Should().Be(3);
        result.Data.Price.Should().Be(42m);
        result.Data.Description.Should().Be("Pickup by bus stop");

        harness.Transport.Status.Should().Be(ETransportStatus.Submitted);
        harness.Transport.TransportNeed!.PersonCount.Should().Be(3);
        harness.Transport.TransportNeed.Price.Should().Be(42m);
        harness.Transport.TransportNeed.Description.Should().Be("Pickup by bus stop");
        harness.UnitOfWork.TransactionCount.Should().Be(1);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(1);
        harness.Notifications.LastRecipientId.Should().Be(harness.DriverId);
        harness.Notifications.LastNotificationType.Should().Be(ENotificationType.RideUpdated);
        harness.Realtime.StatusEvents.Should().ContainSingle(e =>
            e.Event.TransportId == harness.Transport.Id
            && e.Event.Status == "Submitted"
            && e.Participants.Contains(harness.PassengerId)
            && e.Participants.Contains(harness.DriverId));
    }

    [Fact]
    public async Task UpdateRequestAsync_WhenLockedReloadShowsDecision_ReturnsConflictWithoutSavingOrNotifying()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.OnLockAction = t => t.Accept(DateTime.UtcNow);

        var result = await harness.MatchingService.UpdateRequestAsync(
            harness.Transport.Id,
            new UpdateTransportRequest { PersonCount = 2, Price = 20m },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        harness.UnitOfWork.TransportRepo.LockCalls.Should().Be(1);
        harness.Notifications.SentCalls.Should().Be(0);
        harness.Realtime.StatusEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateRequestAsync_WhenAfterDepartureOrOverCapacityOrUnauthorized_ReturnsExpectedErrors()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);

        var pastHarness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddMinutes(-5),
            isNeedAd: false,
            timeProvider: timeProvider);
        var pastResult = await pastHarness.MatchingService.UpdateRequestAsync(
            pastHarness.Transport.Id,
            new UpdateTransportRequest { PersonCount = 1, Price = 10m },
            pastHarness.PassengerId);
        pastResult.Outcome.Should().Be(ServiceOutcome.Conflict);
        pastHarness.Notifications.SentCalls.Should().Be(0);

        var overCapHarness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(3),
            isNeedAd: false,
            timeProvider: timeProvider);
        overCapHarness.Transport.TransportOffer!.AvailableSeatCount = 3;
        overCapHarness.UnitOfWork.TransportRepo.AcceptedSegments = [new BookedSegmentInfo(null, null, 2)];
        var overCapResult = await overCapHarness.MatchingService.UpdateRequestAsync(
            overCapHarness.Transport.Id,
            new UpdateTransportRequest { PersonCount = 2, Price = 20m },
            overCapHarness.PassengerId);
        overCapResult.Outcome.Should().Be(ServiceOutcome.Conflict);
        overCapHarness.Notifications.SentCalls.Should().Be(0);

        var driverForbidden = await overCapHarness.MatchingService.UpdateRequestAsync(
            overCapHarness.Transport.Id,
            new UpdateTransportRequest { PersonCount = 1, Price = 10m },
            overCapHarness.DriverId);
        driverForbidden.Outcome.Should().Be(ServiceOutcome.Forbidden);

        var bystanderForbidden = await overCapHarness.MatchingService.UpdateRequestAsync(
            overCapHarness.Transport.Id,
            new UpdateTransportRequest { PersonCount = 1, Price = 10m },
            Guid.NewGuid());
        bystanderForbidden.Outcome.Should().Be(ServiceOutcome.Forbidden);
    }

    [Fact]
    public async Task UpdateRequestAsync_WhenValuesUnchanged_ReturnsSuccessWithoutDuplicateNotification()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.Transport.TransportNeed!.PersonCount = 1;
        harness.Transport.TransportNeed.Price = 15m;
        harness.Transport.TransportNeed.Description = "Corner";

        var result = await harness.MatchingService.UpdateRequestAsync(
            harness.Transport.Id,
            new UpdateTransportRequest { PersonCount = 1, Price = 15m, Description = "  Corner  " },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.Notifications.SentCalls.Should().Be(0);
        harness.Realtime.StatusEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task AcceptAsync_WhenDriverHasOverlappingAcceptedMatchOnDifferentOffer_ReturnsConflictWithScheduleConflictCode()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.UnitOfWork.TransportRepo.OverlappingUserIds.Add(harness.DriverId);

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be(ApiErrorCodes.ScheduleConflict);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().ContainSingle(c =>
            c.UserId == harness.DriverId
            && c.ExcludeOfferIdForDriver == harness.Transport.TransportOfferId
            && c.ConflictWindow == ScheduleConflictOptions.DefaultDepartureWindow);
    }

    [Fact]
    public async Task AcceptAsync_WhenPassengerHasOverlappingAcceptedMatch_ReturnsConflictWithScheduleConflictCode()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.UnitOfWork.TransportRepo.OverlappingUserIds.Add(harness.PassengerId);

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be(ApiErrorCodes.ScheduleConflict);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.Notifications.SentCalls.Should().Be(0);
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().Contain(c =>
            c.UserId == harness.PassengerId
            && c.ExcludeOfferIdForDriver == null);
    }

    [Fact]
    public async Task AcceptAsync_WhenNeedListingOwnerAcceptsAndDriverHasOverlap_ReturnsConflictWithScheduleConflictCode()
    {
        var harness = CreateMatchHarness(ETransportStatus.Submitted, startAt: null, isNeedAd: true, timeProvider: null);
        harness.UnitOfWork.TransportRepo.OverlappingUserIds.Add(harness.DriverId);

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorCode.Should().Be(ApiErrorCodes.ScheduleConflict);
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(0);
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().Contain(c =>
            c.UserId == harness.PassengerId && c.ExcludeOfferIdForDriver == null);
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().Contain(c =>
            c.UserId == harness.DriverId && c.ExcludeOfferIdForDriver == harness.Transport.TransportOfferId);
    }

    [Fact]
    public async Task AcceptAsync_WhenSiblingMatchOnSameOfferExistsForDriver_SucceedsWithOfferExemption()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        harness.UnitOfWork.TransportRepo.ExcludedDriverOffers.Add((harness.DriverId, harness.Transport.TransportOfferId));

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Accepted");
        harness.UnitOfWork.TransportRepo.TransitionCalls.Should().Be(1);
    }

    [Fact]
    public async Task RequestForOfferAsync_InstantBookWithOverlappingAcceptedMatch_FallsBackToSubmittedWithScheduleConflict()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: timeProvider);
        var offer = harness.Transport.TransportOffer!;
        offer.ConfigureInstantBook(InstantBookPolicy.Create(enabled: true, verifiedOnly: false));
        offer.Price = 15m;
        harness.UnitOfWork.TransportOfferRepo.OfferForUpdate = offer;
        harness.UnitOfWork.TransportRepo.OverlappingUserIds.Add(harness.PassengerId);

        var customService = new RideMatchingService(
            harness.UnitOfWork,
            harness.Notifications,
            harness.Realtime,
            timeProvider: timeProvider,
            scheduleConflictOptions: new ScheduleConflictOptions { DepartureWindow = TimeSpan.FromMinutes(90) });

        var result = await customService.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Submitted");
        result.Data.InstantBookFallback.Should().BeTrue();
        result.Data.InstantBookFallbackReason.Should().Be("ScheduleConflict");
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().ContainSingle(c =>
            c.UserId == harness.PassengerId
            && c.StartAtUtc == offer.StartAt
            && c.ConflictWindow == TimeSpan.FromMinutes(90)
            && c.ExcludeOfferIdForDriver == null);
    }

    [Fact]
    public async Task RequestForOfferAsync_InstantBookWhenDriverHasOverlappingAcceptedMatchOnDifferentOffer_FallsBackToSubmittedWithScheduleConflict()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: timeProvider);
        var offer = harness.Transport.TransportOffer!;
        offer.ConfigureInstantBook(InstantBookPolicy.Create(enabled: true, verifiedOnly: false));
        offer.Price = 15m;
        harness.UnitOfWork.TransportOfferRepo.OfferForUpdate = offer;
        harness.UnitOfWork.TransportRepo.OverlappingUserIds.Add(harness.DriverId);

        var customService = new RideMatchingService(
            harness.UnitOfWork,
            harness.Notifications,
            harness.Realtime,
            timeProvider: timeProvider,
            scheduleConflictOptions: new ScheduleConflictOptions { DepartureWindow = TimeSpan.FromMinutes(90) });

        var result = await customService.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Submitted");
        result.Data.InstantBookFallback.Should().BeTrue();
        result.Data.InstantBookFallbackReason.Should().Be("ScheduleConflict");
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().ContainSingle(c =>
            c.UserId == harness.DriverId
            && c.StartAtUtc == offer.StartAt
            && c.ConflictWindow == TimeSpan.FromMinutes(90)
            && c.ExcludeOfferIdForDriver == offer.Id);
    }

    [Fact]
    public async Task RequestForOfferAsync_InstantBookWhenDriverHasSiblingAcceptedMatchOnSameOffer_SucceedsWithOfferExemption()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: timeProvider);
        var offer = harness.Transport.TransportOffer!;
        offer.ConfigureInstantBook(InstantBookPolicy.Create(enabled: true, verifiedOnly: false));
        offer.Price = 15m;
        harness.UnitOfWork.TransportOfferRepo.OfferForUpdate = offer;
        harness.UnitOfWork.TransportRepo.ExcludedDriverOffers.Add((harness.DriverId, offer.Id));

        var result = await harness.MatchingService.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Accepted");
        result.Data.InstantBookFallback.Should().BeFalse();
        result.Data.InstantBookFallbackReason.Should().BeNull();
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().ContainSingle(c =>
            c.UserId == harness.DriverId
            && c.ExcludeOfferIdForDriver == offer.Id);
    }

    [Fact]
    public async Task OfferForNeedAsync_WithExistingOfferOutsideDepartureCompatibilityWindow_ReturnsConflict()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: true,
            timeProvider: timeProvider);
        var need = harness.Transport.TransportNeed!;
        var offer = harness.Transport.TransportOffer!;
        offer.IsAd = true;
        offer.AvailableSeatCount = 3;
        need.PersonCount = 1;
        need.StartAt = fixedNow.UtcDateTime.AddHours(6);
        offer.StartAt = fixedNow.UtcDateTime.AddHours(9); // 3h difference > 2h compatibility window
        harness.UnitOfWork.TransportNeedRepo.NeedForUpdate = need;
        harness.UnitOfWork.TransportOfferRepo.OfferForUpdate = offer;

        var result = await harness.MatchingService.OfferForNeedAsync(
            need.Id,
            new OfferForNeedRequest { ExistingOfferId = offer.Id },
            harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Conflict);
        result.ErrorMessage.Should().Contain("within 2 hours");
        harness.Notifications.SentCalls.Should().Be(0);
    }

    [Fact]
    public async Task OfferForNeedAsync_WithExistingOfferWithinDepartureCompatibilityWindow_Succeeds()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: true,
            timeProvider: timeProvider);
        var need = harness.Transport.TransportNeed!;
        var offer = harness.Transport.TransportOffer!;
        offer.IsAd = true;
        offer.AvailableSeatCount = 3;
        need.PersonCount = 1;
        need.StartAt = fixedNow.UtcDateTime.AddHours(6);
        offer.StartAt = fixedNow.UtcDateTime.AddHours(8); // exact 2h boundary
        harness.UnitOfWork.TransportNeedRepo.NeedForUpdate = need;
        harness.UnitOfWork.TransportOfferRepo.OfferForUpdate = offer;

        var result = await harness.MatchingService.OfferForNeedAsync(
            need.Id,
            new OfferForNeedRequest { ExistingOfferId = offer.Id },
            harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
    }

    [Fact]
    public async Task AcceptAsync_DualAdMatch_EvaluatesOverlapAgainstOfferStartAtAndRejectsMisalignedTiming()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: true,
            timeProvider: timeProvider);
        var offer = harness.Transport.TransportOffer!;
        var need = harness.Transport.TransportNeed!;
        offer.IsAd = true;
        need.IsAd = true;
        offer.StartAt = fixedNow.UtcDateTime.AddHours(5);
        need.StartAt = fixedNow.UtcDateTime.AddHours(6).AddMinutes(30); // within 2h

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().Contain(c =>
            c.UserId == harness.DriverId
            && c.StartAtUtc == offer.StartAt
            && c.ExcludeOfferIdForDriver == offer.Id);
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().Contain(c =>
            c.UserId == harness.PassengerId
            && c.StartAtUtc == offer.StartAt
            && c.ExcludeOfferIdForDriver == null);

        // If rescheduled outside compatibility window before acceptance, AcceptAsync rejects
        var misalignedHarness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: true,
            timeProvider: timeProvider);
        misalignedHarness.Transport.TransportOffer!.IsAd = true;
        misalignedHarness.Transport.TransportNeed!.IsAd = true;
        misalignedHarness.Transport.TransportOffer.StartAt = fixedNow.UtcDateTime.AddHours(4);
        misalignedHarness.Transport.TransportNeed.StartAt = fixedNow.UtcDateTime.AddHours(8);

        var misalignedResult = await misalignedHarness.Service.AcceptAsync(
            misalignedHarness.Transport.Id,
            misalignedHarness.PassengerId);

        misalignedResult.Outcome.Should().Be(ServiceOutcome.Conflict);
        misalignedResult.ErrorMessage.Should().Contain("within 2 hours");
    }

    [Fact]
    public async Task LifecycleGuards_DualAdMatch_UseOfferStartAtWhenOfferAndNeedStartAtDiffer()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);

        // Case A: Offer.StartAt already passed, Need.StartAt still in the future -> Cancel rejected, Complete/NoShow allowed
        var offerPastHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddMinutes(30),
            isNeedAd: true,
            timeProvider: timeProvider);
        offerPastHarness.Transport.TransportOffer!.IsAd = true;
        offerPastHarness.Transport.TransportNeed!.IsAd = true;
        offerPastHarness.Transport.TransportOffer.StartAt = fixedNow.UtcDateTime.AddMinutes(-30);
        offerPastHarness.Transport.TransportNeed.StartAt = fixedNow.UtcDateTime.AddMinutes(30);

        var cancelAfterOfferResult = await offerPastHarness.Service.CancelAsync(
            offerPastHarness.Transport.Id,
            new CancelTransportRequest { Reason = "Too late" },
            offerPastHarness.PassengerId);
        cancelAfterOfferResult.Outcome.Should().Be(ServiceOutcome.Conflict);

        var completeAfterOfferResult = await offerPastHarness.Service.CompleteAsync(
            offerPastHarness.Transport.Id,
            offerPastHarness.DriverId);
        completeAfterOfferResult.Outcome.Should().Be(ServiceOutcome.Success);

        // Case B: Need.StartAt already passed, Offer.StartAt still in the future -> Complete/NoShow rejected, Cancel allowed
        var offerFutureHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddMinutes(-30),
            isNeedAd: true,
            timeProvider: timeProvider);
        offerFutureHarness.Transport.TransportOffer!.IsAd = true;
        offerFutureHarness.Transport.TransportNeed!.IsAd = true;
        offerFutureHarness.Transport.TransportOffer.StartAt = fixedNow.UtcDateTime.AddMinutes(30);
        offerFutureHarness.Transport.TransportNeed.StartAt = fixedNow.UtcDateTime.AddMinutes(-30);

        var completeBeforeOfferResult = await offerFutureHarness.Service.CompleteAsync(
            offerFutureHarness.Transport.Id,
            offerFutureHarness.DriverId);
        completeBeforeOfferResult.Outcome.Should().Be(ServiceOutcome.Conflict);

        var noShowBeforeOfferResult = await offerFutureHarness.Service.ReportNoShowAsync(
            offerFutureHarness.Transport.Id,
            new ReportNoShowRequest { Reason = "Premature no-show" },
            offerFutureHarness.DriverId);
        noShowBeforeOfferResult.Outcome.Should().Be(ServiceOutcome.Conflict);

        var cancelBeforeOfferResult = await offerFutureHarness.Service.CancelAsync(
            offerFutureHarness.Transport.Id,
            new CancelTransportRequest { Reason = "Still before offer departure" },
            offerFutureHarness.PassengerId);
        cancelBeforeOfferResult.Outcome.Should().Be(ServiceOutcome.Success);
    }

    [Fact]
    public async Task AcceptAsync_LocksParticipantsInSortedGuidOrderAfterParentListingLock_BeforeOverlapChecks()
    {
        var harness = CreateOfferMatchHarness(ETransportStatus.Submitted);
        var events = harness.UnitOfWork.EventLog;
        harness.UnitOfWork.TransportOfferRepo.OnLock = _ => events.Add("OfferLock");
        harness.UnitOfWork.TransportRepo.OnLock = _ => events.Add("ParentListingLock");
        harness.UnitOfWork.UserRepo.OnLockUsers = ids => events.Add($"UserLock:{string.Join(",", ids)}");
        harness.UnitOfWork.TransportRepo.OnOverlapCheck = id => events.Add($"OverlapCheck:{id}");

        var result = await harness.Service.AcceptAsync(harness.Transport.Id, harness.DriverId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        var sortedParticipants = new[] { harness.DriverId, harness.PassengerId }.OrderBy(id => id).ToArray();
        events.Should().HaveCount(4);
        events[0].Should().Be("ParentListingLock");
        events[1].Should().Be($"UserLock:{sortedParticipants[0]},{sortedParticipants[1]}");
        events[2].Should().Be($"OverlapCheck:{harness.DriverId}");
        events[3].Should().Be($"OverlapCheck:{harness.PassengerId}");
    }

    [Fact]
    public async Task RequestForOfferAsync_InstantBookLocksParticipantsInSortedGuidOrderAfterOfferLock_BeforeOverlapChecks()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: timeProvider);
        var offer = harness.Transport.TransportOffer!;
        offer.ConfigureInstantBook(InstantBookPolicy.Create(enabled: true, verifiedOnly: false));
        offer.Price = 15m;
        harness.UnitOfWork.TransportOfferRepo.OfferForUpdate = offer;

        var events = harness.UnitOfWork.EventLog;
        harness.UnitOfWork.TransportOfferRepo.OnLock = _ => events.Add("OfferLock");
        harness.UnitOfWork.UserRepo.OnLockUsers = ids => events.Add($"UserLock:{string.Join(",", ids)}");
        harness.UnitOfWork.TransportRepo.OnOverlapCheck = id => events.Add($"OverlapCheck:{id}");

        var result = await harness.MatchingService.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be("Accepted");
        var sortedParticipants = new[] { harness.DriverId, harness.PassengerId }.OrderBy(id => id).ToArray();
        events.Should().Equal(
            "OfferLock",
            $"UserLock:{sortedParticipants[0]},{sortedParticipants[1]}",
            $"OverlapCheck:{harness.PassengerId}",
            $"OverlapCheck:{harness.DriverId}");
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().ContainSingle(c =>
            c.UserId == harness.PassengerId && c.ExcludeOfferIdForDriver == null);
        harness.UnitOfWork.TransportRepo.OverlapChecks.Should().ContainSingle(c =>
            c.UserId == harness.DriverId && c.ExcludeOfferIdForDriver == offer.Id);
    }

    [Theory]
    [InlineData(1, 0, true, "Submitted", true, "ReliabilityGuardrailNotMet")]
    [InlineData(0, 2, true, "Submitted", true, "ReliabilityGuardrailNotMet")]
    [InlineData(0, 1, true, "Accepted", false, null)]
    [InlineData(1, 2, false, "Accepted", false, null)]
    public async Task RequestForOfferAsync_InstantBookReliabilityGuardrail_EvaluatesNoShowsAndLateCancellations(
        int confirmedNoShowsInWindow,
        int lateCancellationsInWindow,
        bool excludeRecentNoShows,
        string expectedStatus,
        bool expectedFallback,
        string? expectedFallbackReason)
    {
        var fixedNow = new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);
        var harness = CreateMatchHarness(
            ETransportStatus.Submitted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: timeProvider);
        var offer = harness.Transport.TransportOffer!;
        offer.ConfigureInstantBook(InstantBookPolicy.Create(
            enabled: true,
            verifiedOnly: false,
            excludeRecentNoShows: excludeRecentNoShows));
        offer.Price = 15m;
        harness.UnitOfWork.TransportOfferRepo.OfferForUpdate = offer;
        harness.UnitOfWork.TransportRepo.ConfirmedNoShowCountInWindow = confirmedNoShowsInWindow;
        harness.UnitOfWork.TransportRepo.LateCancellationCountInWindow = lateCancellationsInWindow;

        var result = await harness.MatchingService.RequestForOfferAsync(
            offer.Id,
            new RequestForOfferRequest { PersonCount = 1, Price = 15m },
            harness.PassengerId);

        result.Outcome.Should().Be(ServiceOutcome.Success);
        result.Data!.Status.Should().Be(expectedStatus);
        result.Data.InstantBookFallback.Should().Be(expectedFallback);
        result.Data.InstantBookFallbackReason.Should().Be(expectedFallbackReason);
        harness.UnitOfWork.TransportRepo.GetReliabilityMetricsCalls.Should().Be(0);
        if (excludeRecentNoShows)
        {
            harness.UnitOfWork.TransportRepo.GetConfirmedNoShowCountCalls.Should().Be(1);
            harness.UnitOfWork.TransportRepo.LastNoShowWindowStartUtc.Should().Be(fixedNow.UtcDateTime.AddDays(-90));
            if (confirmedNoShowsInWindow == 0)
            {
                harness.UnitOfWork.TransportRepo.GetLateCancellationCountCalls.Should().Be(1);
                harness.UnitOfWork.TransportRepo.LastLateCancelWindowStartUtc.Should().Be(fixedNow.UtcDateTime.AddDays(-90));
            }
            else
            {
                harness.UnitOfWork.TransportRepo.GetLateCancellationCountCalls.Should().Be(0);
            }
        }
        else
        {
            harness.UnitOfWork.TransportRepo.GetConfirmedNoShowCountCalls.Should().Be(0);
            harness.UnitOfWork.TransportRepo.GetLateCancellationCountCalls.Should().Be(0);
        }
    }

    private static TestHarness CreateMatchHarness(
        ETransportStatus initialStatus,
        DateTime? startAt,
        bool isNeedAd,
        TimeProvider? timeProvider,
        DateTime? noShowReportedAtUtc = null,
        string? cancellationReason = null)
    {
        var effectiveStartAt = startAt ?? DateTime.UtcNow.AddDays(2);
        var nowUtc = timeProvider?.GetUtcNow().UtcDateTime ?? DateTime.UtcNow;
        var driverId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var needId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var transportId = Guid.NewGuid();

        var need = new TransportNeed
        {
            Id = needId,
            UserId = passengerId,
            PersonCount = 1,
            IsAd = isNeedAd,
            StartAt = effectiveStartAt
        };

        var offer = new TransportOffer
        {
            Id = offerId,
            UserId = driverId,
            AvailableSeatCount = 2,
            IsAd = !isNeedAd,
            StartAt = effectiveStartAt
        };

        var transport = new Transport
        {
            Id = transportId,
            UserId = isNeedAd ? driverId : passengerId,
            TransportNeedId = needId,
            TransportNeed = need,
            TransportOfferId = offerId,
            TransportOffer = offer
        };

        switch (initialStatus)
        {
            case ETransportStatus.Submitted:
                break;
            case ETransportStatus.Accepted:
                transport.Accept(nowUtc);
                break;
            case ETransportStatus.Denied:
                transport.Decline(nowUtc);
                break;
            case ETransportStatus.Cancelled:
                transport.Cancel(cancellationReason);
                break;
            case ETransportStatus.Completed:
                transport.Accept(nowUtc);
                transport.Complete();
                break;
            case ETransportStatus.NoShow:
                transport.Accept(nowUtc);
                transport.ReportNoShow(passengerId, noShowReportedAtUtc ?? nowUtc);
                break;
            case ETransportStatus.Expired:
                transport.Expire();
                break;
        }

        var unitOfWork = new StubUnitOfWork(transport);
        var notifications = new StubNotificationService();
        var realtime = new RecordingRealtimeNotifier();
        var service = new RideLifecycleService(unitOfWork, notifications, realtime, timeProvider: timeProvider);
        var matchingService = new RideMatchingService(unitOfWork, notifications, realtime, timeProvider: timeProvider);
        var queryService = new RideScheduleQueryService(unitOfWork, timeProvider: timeProvider);
        var harness = new TestHarness(driverId, passengerId, transport, unitOfWork, notifications, realtime, service, matchingService, queryService);
        unitOfWork.TransportRepo.OnLock = t => harness.OnLockAction?.Invoke(t);
        return harness;
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class TestHarness(
        Guid driverId,
        Guid passengerId,
        Transport transport,
        StubUnitOfWork unitOfWork,
        StubNotificationService notifications,
        RecordingRealtimeNotifier realtime,
        RideLifecycleService service,
        RideMatchingService matchingService,
        RideScheduleQueryService queryService)
    {
        public Guid DriverId { get; } = driverId;
        public Guid PassengerId { get; } = passengerId;
        public Transport Transport { get; } = transport;
        public StubUnitOfWork UnitOfWork { get; } = unitOfWork;
        public StubNotificationService Notifications { get; } = notifications;
        public RecordingRealtimeNotifier Realtime { get; } = realtime;
        public RideLifecycleService Service { get; } = service;
        public RideMatchingService MatchingService { get; } = matchingService;
        public RideScheduleQueryService QueryService { get; } = queryService;
        public Action<Transport>? OnLockAction { get; set; }
    }

    private sealed class StubUnitOfWork(Transport transport) : IUnitOfWork
    {
        public List<string> EventLog { get; } = [];
        public int TransactionCount { get; private set; }
        public int ClearChangeTrackerCalls { get; private set; }
        public StubTransportRepository TransportRepo { get; } = new(transport);
        public StubTransportNeedRepository TransportNeedRepo { get; } = new();
        public StubTransportOfferRepository TransportOfferRepo { get; } = new();
        public StubNotificationRepository NotificationRepo { get; } = new();
        public StubReviewRepository ReviewRepo { get; } = new();
        public StubReportRepository ReportRepo { get; } = new();
        public StubUserBlockRepository UserBlockRepo { get; } = new();
        public StubUserRepository UserRepo { get; } = new();

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => TransportNeedRepo;
        public ITransportOfferRepository TransportOffers => TransportOfferRepo;
        public ITransportRepository Transports => TransportRepo;
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => NotificationRepo;
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => new NoOpTripShareRepository();
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => ReviewRepo;
        public IReportRepository Reports => ReportRepo;
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => UserBlockRepo;
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => UserRepo;

        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() => ClearChangeTrackerCalls++;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);

        public Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> action,
            CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return action(cancellationToken);
        }

        public Task<ServiceResult> ExecuteInTransactionAsync(
            Func<CancellationToken, Task<ServiceResult>> action,
            CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return action(cancellationToken);
        }

        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<ServiceResult<T>>> action,
            CancellationToken cancellationToken = default) where T : notnull
        {
            TransactionCount++;
            return action(cancellationToken);
        }
    }

    private sealed class StubTransportNeedRepository : ITransportNeedRepository
    {
        public TransportNeed? NeedForUpdate { get; set; }
        public Action<TransportNeed>? OnLock { get; set; }

        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, int? maxPersonCount = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeedModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(NeedForUpdate?.Id == id ? NeedForUpdate : null);
        public Task<TransportNeed?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportNeed?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(TransportNeed need, CancellationToken cancellationToken = default)
        {
            OnLock?.Invoke(need);
            return Task.CompletedTask;
        }
        public Task<TransportNeed?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportNeed>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportNeed>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public TransportNeed Add(TransportNeed transportNeed) => throw new NotSupportedException();
        public void Update(TransportNeed transportNeed) => throw new NotSupportedException();
        public void Remove(TransportNeed transportNeed) => throw new NotSupportedException();
        public void RemoveRange(IEnumerable<TransportNeed> transportNeeds) => throw new NotSupportedException();
    }

    private sealed class StubTransportOfferRepository : ITransportOfferRepository
    {
        public TransportOffer? OfferForUpdate { get; set; }
        public Action<TransportOffer>? OnLock { get; set; }

        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(OfferForUpdate?.Id == id ? OfferForUpdate : null);
        public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default)
        {
            OnLock?.Invoke(offer);
            return Task.CompletedTask;
        }
        public Task<TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public TransportOffer Add(TransportOffer transportOffer) => throw new NotSupportedException();
        public void Update(TransportOffer transportOffer) => throw new NotSupportedException();
        public void Remove(TransportOffer transportOffer) => throw new NotSupportedException();
        public void RemoveRange(IEnumerable<TransportOffer> transportOffers) => throw new NotSupportedException();
        public void RemoveStopLocations(IEnumerable<TransportOfferStop> stopLocations) => throw new NotSupportedException();
    }

    [Fact]
    public async Task CooldownMutationFlows_AcquireUserLockAfterTransportAndReportLocks_BeforeReadingCountsOrUpdatingCooldown()
    {
        var fixedNow = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var timeProvider = new MutableTimeProvider(fixedNow);

        // 1. ReportNoShowAsync: Listing/TransportLock -> UserLock -> CountNoShow -> SetCooldown
        var reportHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(-2),
            isNeedAd: false,
            timeProvider: timeProvider);
        reportHarness.UnitOfWork.TransportRepo.ConfirmedNoShowCountInWindow = NoShowPolicyHelper.CooldownThreshold;
        var reportEvents = new List<string>();
        reportHarness.UnitOfWork.TransportRepo.OnLock = _ => reportEvents.Add("TransportLock");
        reportHarness.UnitOfWork.UserRepo.OnLockUsers = ids => reportEvents.Add($"UserLock:{string.Join(",", ids)}");
        reportHarness.UnitOfWork.ReportRepo.OnAdd = _ => reportEvents.Add("AddReport");
        reportHarness.UnitOfWork.TransportRepo.OnNoShowCountRead = () => reportEvents.Add("ReadNoShowCount");
        reportHarness.UnitOfWork.UserRepo.OnSetCooldown = () => reportEvents.Add("SetCooldown");

        var reportResult = await reportHarness.Service.ReportNoShowAsync(
            reportHarness.Transport.Id,
            new ReportNoShowRequest { Reason = "No show" },
            reportHarness.PassengerId);
        reportResult.Outcome.Should().Be(ServiceOutcome.Success);
        var orderedReportUsers = new[] { reportHarness.PassengerId, reportHarness.DriverId }.OrderBy(id => id).ToArray();
        reportEvents.Should().Equal(
            "TransportLock",
            $"UserLock:{orderedReportUsers[0]},{orderedReportUsers[1]}",
            "AddReport",
            "ReadNoShowCount",
            "SetCooldown");

        // 2. DisputeNoShowAsync: Listing/TransportLock -> ReportLock -> UserLock -> ReadCounts -> SetCooldown
        var disputeHarness = CreateMatchHarness(
            ETransportStatus.NoShow,
            startAt: fixedNow.UtcDateTime.AddHours(-2),
            isNeedAd: false,
            timeProvider: timeProvider,
            noShowReportedAtUtc: fixedNow.UtcDateTime.AddHours(-1));
        disputeHarness.UnitOfWork.ReportRepo.Add(Report.CreateForNoShow(
            disputeHarness.PassengerId,
            disputeHarness.Transport.Id,
            disputeHarness.DriverId,
            disputeHarness.Transport.TransportOfferId,
            EReportTargetAdType.Offer,
            "No show"));
        disputeHarness.UnitOfWork.UserRepo.Cooldowns[disputeHarness.DriverId] = fixedNow.UtcDateTime.AddDays(5);
        disputeHarness.UnitOfWork.TransportRepo.ConfirmedNoShowCountInWindow = 0;
        disputeHarness.UnitOfWork.TransportRepo.LateCancellationCountInWindow = 0;
        var disputeEvents = new List<string>();
        disputeHarness.UnitOfWork.TransportRepo.OnLock = _ => disputeEvents.Add("TransportLock");
        disputeHarness.UnitOfWork.ReportRepo.OnLock = _ => disputeEvents.Add("ReportLock");
        disputeHarness.UnitOfWork.UserRepo.OnLockUsers = ids => disputeEvents.Add($"UserLock:{string.Join(",", ids)}");
        disputeHarness.UnitOfWork.TransportRepo.OnNoShowCountRead = () => disputeEvents.Add("ReadNoShowCount");
        disputeHarness.UnitOfWork.TransportRepo.OnLateCancelCountRead = () => disputeEvents.Add("ReadLateCancelCount");
        disputeHarness.UnitOfWork.UserRepo.OnSetCooldown = () => disputeEvents.Add("SetCooldown");

        var disputeResult = await disputeHarness.Service.DisputeNoShowAsync(
            disputeHarness.Transport.Id,
            new DisputeNoShowRequest { Reason = "Ride took place" },
            disputeHarness.DriverId);
        disputeResult.Outcome.Should().Be(ServiceOutcome.Success);
        disputeEvents.Should().Equal(
            "TransportLock",
            "ReportLock",
            $"UserLock:{disputeHarness.DriverId}",
            "ReadNoShowCount",
            "ReadLateCancelCount",
            "SetCooldown");

        // 3. CancelAsync (late cancellation): Listing/TransportLock -> UserLock -> ReadLateCancelCount -> SetCooldown
        var cancelHarness = CreateMatchHarness(
            ETransportStatus.Accepted,
            startAt: fixedNow.UtcDateTime.AddHours(6),
            isNeedAd: false,
            timeProvider: timeProvider);
        cancelHarness.UnitOfWork.TransportRepo.LateCancellationCountInWindow =
            NoShowPolicyHelper.LateCancellationCooldownThreshold;
        var cancelEvents = new List<string>();
        cancelHarness.UnitOfWork.TransportRepo.OnLock = _ => cancelEvents.Add("TransportLock");
        cancelHarness.UnitOfWork.UserRepo.OnLockUsers = ids => cancelEvents.Add($"UserLock:{string.Join(",", ids)}");
        cancelHarness.UnitOfWork.TransportRepo.OnLateCancelCountRead = () => cancelEvents.Add("ReadLateCancelCount");
        cancelHarness.UnitOfWork.UserRepo.OnSetCooldown = () => cancelEvents.Add("SetCooldown");

        var cancelResult = await cancelHarness.Service.CancelAsync(
            cancelHarness.Transport.Id,
            new CancelTransportRequest { Reason = "Emergency" },
            cancelHarness.PassengerId);
        cancelResult.Outcome.Should().Be(ServiceOutcome.Success);
        cancelEvents.Should().Equal(
            "TransportLock",
            $"UserLock:{cancelHarness.PassengerId}",
            "ReadLateCancelCount",
            "SetCooldown");
    }

    private sealed class StubTransportRepository(Transport transport) : ITransportRepository
    {
        private readonly object _reminderSync = new();
        private Transport? _addedTransport;
        public int LockCalls { get; private set; }
        public int TransitionCalls { get; private set; }
        public bool RejectTransition { get; set; }
        public Action<Transport>? OnLock { get; set; }
        public IReadOnlyList<BookedSegmentInfo> AcceptedSegments { get; set; } = [];
        public int LateCancellationCountInWindow { get; set; }
        public DateTime? LastLateCancelWindowStartUtc { get; private set; }
        public int ConfirmedNoShowCountInWindow { get; set; }
        public DateTime? LastNoShowWindowStartUtc { get; private set; }
        public int GetConfirmedNoShowCountCalls { get; private set; }
        public int GetLateCancellationCountCalls { get; private set; }
        public int GetReliabilityMetricsCalls { get; private set; }
        public HashSet<Guid> OverlappingUserIds { get; } = [];
        public HashSet<(Guid DriverId, Guid OfferId)> ExcludedDriverOffers { get; } = [];
        public List<(Guid UserId, DateTime StartAtUtc, TimeSpan ConflictWindow, Guid? ExcludeOfferIdForDriver)> OverlapChecks { get; } = [];
        public Action<Guid>? OnOverlapCheck { get; set; }
        public Action? OnNoShowCountRead { get; set; }
        public Action? OnLateCancelCountRead { get; set; }

        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Transport?>(id == transport.Id ? transport : null);

        public Task LockParentListingForDecisionAsync(Transport target, CancellationToken cancellationToken = default)
        {
            LockCalls++;
            OnLock?.Invoke(target);
            return Task.CompletedTask;
        }

        public Task<bool> TryTransitionDecisionStatusAsync(
            Transport target,
            ETransportStatus expectedStatus,
            ETransportStatus newStatus,
            string? cancellationReason = null,
            DateTime? respondedAtUtc = null,
            Guid? cancelledByUserId = null,
            DateTime? cancelledAtUtc = null,
            bool? isLateCancellation = null,
            bool? wasAccepted = null,
            CancellationToken cancellationToken = default)
        {
            TransitionCalls++;
            if (RejectTransition || target.IsDeleted || target.Status != expectedStatus)
            {
                return Task.FromResult(false);
            }

            switch (newStatus)
            {
                case ETransportStatus.Accepted:
                    target.Accept(respondedAtUtc ?? DateTime.UtcNow);
                    break;
                case ETransportStatus.Denied:
                    target.Decline(respondedAtUtc ?? DateTime.UtcNow);
                    break;
                case ETransportStatus.Cancelled:
                    target.Cancel(cancellationReason, cancelledByUserId, cancelledAtUtc, isLateCancellation ?? false);
                    break;
                case ETransportStatus.Completed:
                    target.Complete();
                    break;
                case ETransportStatus.Expired:
                    target.Expire();
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported decision transition to '{newStatus}'.");
            }

            return Task.FromResult(true);
        }

        public Task<bool> TryCompleteAndClaimReviewRemindersAsync(
            Transport target,
            DateTime completedAtUtc,
            DateTime reviewRemindersClaimedUntilUtc,
            CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                TransitionCalls++;
                if (RejectTransition || target.IsDeleted || target.Status != ETransportStatus.Accepted)
                {
                    return Task.FromResult(false);
                }

                target.Complete(reviewRemindersClaimedUntilUtc);
                return Task.FromResult(true);
            }
        }

        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default)
        {
            var match = id == transport.Id
                ? transport
                : _addedTransport?.Id == id
                    ? _addedTransport
                    : null;
            if (match == null)
            {
                return Task.FromResult<TransportMatchModel?>(null);
            }

            return Task.FromResult<TransportMatchModel?>(new TransportMatchModel
            {
                Id = match.Id,
                TransportNeedId = match.TransportNeedId,
                TransportOfferId = match.TransportOfferId,
                SubmitterUserId = match.UserId,
                Status = match.Status.ToString(),
                PersonCount = match.TransportNeed?.PersonCount ?? 0,
                AvailableSeatCount = match.TransportOffer?.AvailableSeatCount ?? 0,
                Price = match.TransportNeed?.IsAd == true
                    ? (match.TransportOffer?.Price ?? 0)
                    : (match.TransportNeed?.Price ?? 0),
                Description = match.TransportNeed?.IsAd == true
                    ? match.TransportOffer?.Description
                    : match.TransportNeed?.Description,
                CancellationReason = match.CancellationReason,
                NoShowReason = match.NoShowReason
            });
        }

        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AcceptedSegments.Sum(s => s.PersonCount));

        public Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AcceptedSegments);

        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) =>
            Task.FromResult<int?>(null);

        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default)
        {
            if (id != transport.Id || transport.IsDeleted || transport.TransportNeed == null || transport.TransportOffer == null)
            {
                return Task.FromResult<TransportChatAccessInfo?>(null);
            }

            return Task.FromResult<TransportChatAccessInfo?>(new TransportChatAccessInfo(
                transport.Id,
                transport.Status,
                transport.TransportNeed.UserId,
                transport.TransportOffer.UserId,
                transport.TransportNeed.IsAd ? transport.TransportNeedId : transport.TransportOfferId,
                transport.TransportNeed.IsAd));
        }
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasOverlappingAcceptedMatchAsync(
            Guid userId,
            DateTime startAtUtc,
            TimeSpan conflictWindow,
            Guid? excludeOfferIdForDriver = null,
            CancellationToken cancellationToken = default)
        {
            OnOverlapCheck?.Invoke(userId);
            OverlapChecks.Add((userId, startAtUtc, conflictWindow, excludeOfferIdForDriver));
            if (excludeOfferIdForDriver.HasValue && ExcludedDriverOffers.Contains((userId, excludeOfferIdForDriver.Value)))
            {
                return Task.FromResult(false);
            }

            return Task.FromResult(OverlappingUserIds.Contains(userId));
        }
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConversationsResponse> GetConversationsPagedAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<DueRideCompletionInfo>>([]);
        public Task<bool> TryMarkAsCompletedAsync(Guid transportId, DateTime completedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(Guid transportId, CancellationToken cancellationToken = default)
        {
            if (transportId != transport.Id)
            {
                return Task.FromResult<DueRideCompletionInfo?>(null);
            }

            return Task.FromResult<DueRideCompletionInfo?>(new DueRideCompletionInfo(
                transport.Id,
                transport.TransportNeed!.UserId,
                "p@rideshare.ee",
                "Passenger",
                false,
                transport.TransportOffer!.UserId,
                "d@rideshare.ee",
                "Driver",
                false,
                "Tallinn",
                "Tartu",
                transport.TransportOffer.StartAt,
                transport.TransportNeedId,
                transport.TransportOfferId));
        }

        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(int batchSize, CancellationToken cancellationToken = default) =>
            GetPendingReviewRemindersAsync(DateTime.UtcNow, batchSize, cancellationToken);

        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                if (transport.IsDeleted
                    || transport.Status != ETransportStatus.Completed
                    || transport.ReviewRemindersProcessedAt != null
                    || (transport.ReviewRemindersClaimedUntilUtc != null && transport.ReviewRemindersClaimedUntilUtc > utcNow)
                    || transport.TransportNeed == null
                    || transport.TransportOffer == null)
                {
                    return Task.FromResult<IReadOnlyList<DueRideCompletionInfo>>([]);
                }

                return Task.FromResult<IReadOnlyList<DueRideCompletionInfo>>(
                [
                    new DueRideCompletionInfo(
                        transport.Id,
                        transport.TransportNeed.UserId,
                        "p@rideshare.ee",
                        "Passenger",
                        false,
                        transport.TransportOffer.UserId,
                        "d@rideshare.ee",
                        "Driver",
                        false,
                        "Tallinn",
                        "Tartu",
                        transport.TransportOffer.StartAt,
                        transport.TransportNeedId,
                        transport.TransportOfferId)
                ]);
            }
        }

        public Task<bool> TryClaimReviewRemindersAsync(Guid transportId, DateTime utcNow, DateTime leaseUntilUtc, CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                if (transportId != transport.Id
                    || transport.IsDeleted
                    || transport.Status != ETransportStatus.Completed
                    || transport.ReviewRemindersProcessedAt != null
                    || (transport.ReviewRemindersClaimedUntilUtc != null && transport.ReviewRemindersClaimedUntilUtc > utcNow))
                {
                    return Task.FromResult(false);
                }

                return Task.FromResult(transport.TryClaimReviewReminders(utcNow, leaseUntilUtc));
            }
        }

        public Task ReleaseReviewRemindersClaimAsync(Guid transportId, CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                if (transportId == transport.Id && transport.ReviewRemindersProcessedAt == null)
                {
                    transport.ReleaseReviewRemindersClaim();
                }
            }

            return Task.CompletedTask;
        }

        public Task MarkReviewRemindersProcessedAsync(Guid transportId, DateTime processedAtUtc, CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                if (transportId == transport.Id && transport.ReviewRemindersProcessedAt == null)
                {
                    transport.MarkReviewRemindersProcessed(processedAtUtc);
                }
            }

            return Task.CompletedTask;
        }
        public Task<bool> TryReportNoShowAsync(Transport target, ETransportStatus expectedStatus, Guid reportedByUserId, DateTime reportedAtUtc, string? reason, CancellationToken cancellationToken = default)
        {
            TransitionCalls++;
            if (RejectTransition || target.IsDeleted || target.Status != expectedStatus)
            {
                return Task.FromResult(false);
            }

            target.ReportNoShow(reportedByUserId, reportedAtUtc, reason);
            return Task.FromResult(true);
        }
        public Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OverdueSubmittedMatchInfo>>([]);
        public Task<bool> TryMarkAsExpiredAsync(Guid transportId, DateTime expiredAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetCompletedRidesCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetNoShowCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetConfirmedNoShowCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
        {
            GetConfirmedNoShowCountCalls++;
            OnNoShowCountRead?.Invoke();
            LastNoShowWindowStartUtc = windowStartUtc;
            return Task.FromResult(ConfirmedNoShowCountInWindow);
        }
        public Task<int> GetLateCancellationCountInWindowAsync(Guid userId, DateTime windowStartUtc, CancellationToken cancellationToken = default)
        {
            GetLateCancellationCountCalls++;
            OnLateCancelCountRead?.Invoke();
            LastLateCancelWindowStartUtc = windowStartUtc;
            return Task.FromResult(LateCancellationCountInWindow);
        }
        public Task<RideShare.Application.DTOs.Identity.UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            GetReliabilityMetricsCalls++;
            throw new NotSupportedException("Full reliability metrics fan-out should not be invoked during Instant Book eligibility evaluation.");
        }
        public Task<int> GetActiveUpcomingMatchCountForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(IReadOnlyCollection<Guid> offerIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(IReadOnlyCollection<Guid> needIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(Guid offerId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(Guid needId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlySet<Guid>> CancelMatchesAsync(IReadOnlyCollection<Guid> transportIds, IReadOnlyCollection<ETransportStatus> allowedStatuses, string cancellationReason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(Guid userAId, Guid userBId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(Guid userAId, Guid userBId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(DateTime minStartAtUtc, DateTime maxStartAtUtc, int batchSize, DateTime? afterStartAtUtc = null, Guid? afterTransportId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Transport Add(Transport entity)
        {
            if (entity.Id == Guid.Empty)
            {
                entity.Id = Guid.NewGuid();
            }

            _addedTransport = entity;
            return entity;
        }

        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class NoOpTripShareRepository : ITripShareRepository
    {
        public Task<TripShare?> GetActiveByTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<TripShare?>(null);
        public Task<PublicTripShareModel?> GetPublicByTokenAsync(string token, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<PublicTripShareModel?>(null);
        public Task<int> RevokeActiveForTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ExpireActiveForTransportsAsync(IReadOnlyCollection<Guid> transportIds, DateTime maxExpiresAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public TripShare Add(TripShare share) => share;
    }

    private sealed class StubNotificationRepository : INotificationRepository
    {
        public Task<HashSet<Guid>> GetNotifiedUserIdsForTransportAsync(Guid transportId, Guid passengerUserId, Guid driverUserId, ENotificationType type, CancellationToken cancellationToken = default) =>
            Task.FromResult(new HashSet<Guid>());
        public Task<PagedResult<RideShare.Application.DTOs.Notification.NotificationModel>> GetForUserAsync(Guid userId, int page, int pageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> MarkAllAsReadAsync(Guid userId, DateTime readAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationRecipientInfo?> GetRecipientInfoAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, string?>> GetPreferredLocalesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Notification Add(Notification notification) => throw new NotSupportedException();
    }

    private sealed class StubReviewRepository : IReviewRepository
    {
        public Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(Guid transportId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new HashSet<Guid>());
        public Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Review.ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Review.UserRatingSummaryModel> GetSummaryForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, RideShare.Application.DTOs.Review.ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Review.ReviewModel>> GetPagedForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, RideShare.Application.DTOs.Review.ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid revieweeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Review Add(Review review) => throw new NotSupportedException();
    }

    private sealed class StubReportRepository : IReportRepository
    {
        public List<Report> Added { get; } = [];
        public Action<Report>? OnLock { get; set; }
        public Action<Report>? OnAdd { get; set; }
        public Task<PagedResult<RideShare.Application.DTOs.Moderation.ReportModel>> GetAllAsync(EReportStatus? status, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, EReportCategory? category = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Report?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(Report report, CancellationToken cancellationToken = default)
        {
            OnLock?.Invoke(report);
            return Task.CompletedTask;
        }
        public Task<Report?> GetLatestNoShowReportByTransportIdAsync(Guid transportId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Added.LastOrDefault(r => !r.IsDeleted && r.TransportId == transportId && r.Category == EReportCategory.NoShow));
        public Task<RideShare.Application.DTOs.Moderation.ReportModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Moderation.AdminUserModel>> GetUsersAsync(string? search, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Report Add(Report report)
        {
            OnAdd?.Invoke(report);
            Added.Add(report);
            return report;
        }
    }

    private sealed class StubUserBlockRepository : IUserBlockRepository
    {
        private readonly HashSet<(Guid BlockerId, Guid BlockedUserId)> _blocks = [];

        public void AddBlock(Guid blockerId, Guid blockedUserId) => _blocks.Add((blockerId, blockedUserId));

        public Task<PagedResult<RideShare.Application.DTOs.Identity.BlockedUserModel>> GetPagedByBlockerAsync(Guid blockerId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Identity.BlockedUserModel?> GetDtoByIdAsync(Guid id, Guid blockerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserBlock?> GetActiveBlockAsync(Guid blockerId, Guid targetId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsBlockedAsync(Guid blockerId, Guid blockedUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_blocks.Contains((blockerId, blockedUserId)));
        public Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(Guid actingUserId, IReadOnlyCollection<Guid> candidateUserIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(
                candidateUserIds
                    .Where(candidateId => _blocks.Contains((actingUserId, candidateId)) || _blocks.Contains((candidateId, actingUserId)))
                    .ToHashSet());
        public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public UserBlock Add(UserBlock userBlock) => throw new NotSupportedException();
        public void Remove(UserBlock userBlock) => throw new NotSupportedException();
    }

    private sealed class StubUserRepository : IUserRepository
    {
        public HashSet<Guid> InactiveUserIds { get; } = [];
        public Dictionary<Guid, DateTime?> Cooldowns { get; } = [];
        public Action<IReadOnlyCollection<Guid>>? OnLockUsers { get; set; }
        public Action? OnSetCooldown { get; set; }

        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<PublicUserBasicInfo?>(null);

        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(!InactiveUserIds.Contains(userId));

        public Task<DateTime?> GetNoShowCooldownUntilAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Cooldowns.GetValueOrDefault(userId));

        public Task SetNoShowCooldownUntilAsync(Guid userId, DateTime? cooldownUntilUtc, CancellationToken cancellationToken = default)
        {
            OnSetCooldown?.Invoke();
            Cooldowns[userId] = cooldownUntilUtc;
            return Task.CompletedTask;
        }

        public Task LockUsersForUpdateAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default)
        {
            OnLockUsers?.Invoke(userIds);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public bool ThrowOnBroadcast { get; set; }
        public List<(IReadOnlyCollection<Guid> Participants, MatchStatusChangedEvent Event)> StatusEvents { get; } = [];
        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, RideShare.Application.DTOs.Notification.NotificationModel notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default)
        {
            if (ThrowOnBroadcast)
            {
                throw new InvalidOperationException("Simulated realtime failure.");
            }

            StatusEvents.Add((participantUserIds, matchStatusChanged));
            return Task.CompletedTask;
        }
    }

    private sealed class StubNotificationService : INotificationService
    {
        public bool ThrowOnNotify { get; set; }
        public bool ThrowOnNotifyManyOnce { get; set; }
        public Func<Task>? OnNotifyManyAsync { get; set; }
        public int SentCalls { get; private set; }
        public Guid? LastRecipientId { get; private set; }
        public ENotificationType? LastNotificationType { get; private set; }
        public List<(ENotificationType Type, IReadOnlyList<NotificationRecipientPayload> Recipients)> ManyBatches { get; } = [];
        public List<(Guid RecipientUserId, ENotificationType Type, NotificationTemplate Template, string? LinkUrl, Guid? RelatedTransportId)> TemplatedCalls { get; } = [];

        public Task NotifyTemplatedAsync(
            Guid recipientUserId,
            ENotificationType type,
            NotificationTemplate notificationTemplate,
            string? linkUrl = null,
            Guid? relatedTransportId = null,
            CancellationToken cancellationToken = default)
        {
            if (ThrowOnNotify)
            {
                throw new InvalidOperationException("Simulated notification DB failure.");
            }

            TemplatedCalls.Add((recipientUserId, type, notificationTemplate, linkUrl, relatedTransportId));
            var rendered = NotificationLocalizer.Render(notificationTemplate, SupportedLocales.DefaultLocale);
            return NotifyAsync(
                recipientUserId,
                type,
                rendered.Title,
                rendered.Body,
                linkUrl,
                relatedTransportId,
                cancellationToken);
        }

        public Task NotifyAsync(
            Guid recipientUserId,
            ENotificationType type,
            string title,
            string body,
            string? linkUrl = null,
            Guid? relatedTransportId = null,
            CancellationToken cancellationToken = default)
        {
            if (ThrowOnNotify)
            {
                throw new InvalidOperationException("Simulated notification DB failure.");
            }

            SentCalls++;
            LastRecipientId = recipientUserId;
            LastNotificationType = type;
            return Task.CompletedTask;
        }

        public async Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default)
        {
            if (OnNotifyManyAsync != null)
            {
                await OnNotifyManyAsync();
            }

            if (ThrowOnNotifyManyOnce)
            {
                ThrowOnNotifyManyOnce = false;
                throw new InvalidOperationException("Simulated reminder notification failure.");
            }

            lock (ManyBatches)
            {
                ManyBatches.Add((type, recipients));
            }
        }

        public Task<RideShare.Application.DTOs.Notification.NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<RideShare.Application.DTOs.Notification.NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Notification.MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Notification.NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Notification.NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, RideShare.Application.DTOs.Notification.UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}