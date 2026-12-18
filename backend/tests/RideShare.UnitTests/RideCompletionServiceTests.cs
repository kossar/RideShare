using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class RideCompletionServiceTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task CompleteDueRidesAsync_TransitionsDueRidesAndNotifiesBothParticipants()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var dueRide = new DueRideCompletionInfo(
            transportId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            driverId,
            "driver@rideshare.ee",
            "Marten Mägi",
            false,
            "Tallinn",
            "Tartu",
            FixedNow.AddHours(-7));

        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(dueRide);
        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(1);
        uow.TransportRepo.LastCutoffUtc.Should().Be(FixedNow.AddHours(-6));
        uow.TransportRepo.CompletedIds.Should().ContainSingle().Which.Should().Be(transportId);
        notifier.Batches.Should().ContainSingle();

        var batch = notifier.Batches[0];
        batch.Type.Should().Be(ENotificationType.ReviewReminder);
        batch.Recipients.Should().HaveCount(2);
        batch.Recipients.Select(r => r.RecipientUserId).Should().BeEquivalentTo([passengerId, driverId]);
        batch.Recipients.Should().OnlyContain(r =>
            r.LinkUrl == $"/my-schedule?reviewTransportId={transportId}"
            && r.RelatedTransportId == transportId
            && r.Title == "Rate your ride: Tallinn → Tartu");
    }

    [Fact]
    public async Task CompleteDueRidesAsync_IsIdempotent_WhenTransitionOrNotificationAlreadyOccurred()
    {
        var alreadyCompletedId = Guid.NewGuid();
        var alreadyNotifiedId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(new DueRideCompletionInfo(
            alreadyCompletedId,
            passengerId,
            "p@rideshare.ee",
            "P",
            false,
            driverId,
            "d@rideshare.ee",
            "D",
            false,
            "Tallinn",
            "Pärnu",
            FixedNow.AddHours(-8)));
        uow.TransportRepo.DueRides.Add(new DueRideCompletionInfo(
            alreadyNotifiedId,
            passengerId,
            "p@rideshare.ee",
            "P",
            false,
            driverId,
            "d@rideshare.ee",
            "D",
            false,
            "Tartu",
            "Narva",
            FixedNow.AddHours(-9)));

        // Simulate concurrent worker already transitioning first ride
        uow.TransportRepo.RejectTransitionIds.Add(alreadyCompletedId);
        // Simulate passenger already notified and driver already reviewed on second ride
        uow.NotificationRepo.NotifiedByTransport[alreadyNotifiedId] = [passengerId];
        uow.ReviewRepo.ReviewersByTransport[alreadyNotifiedId] = [driverId];

        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(1);
        notifier.Batches.Should().BeEmpty();
    }

    [Fact]
    public async Task CompleteDueRidesAsync_HandlesCancellationCleanly()
    {
        var uow = new StubUnitOfWork();
        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task CompleteDueRidesAsync_ContinuesBatchWhenNotificationFailsForOneRide()
    {
        var failingTransportId = Guid.NewGuid();
        var succeedingTransportId = Guid.NewGuid();
        var p1 = Guid.NewGuid();
        var d1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        var d2 = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(new DueRideCompletionInfo(
            failingTransportId, p1, "p1@test.ee", "P1", false, d1, "d1@test.ee", "D1", false, "A", "B", FixedNow.AddHours(-8)));
        uow.TransportRepo.DueRides.Add(new DueRideCompletionInfo(
            succeedingTransportId, p2, "p2@test.ee", "P2", false, d2, "d2@test.ee", "D2", false, "C", "D", FixedNow.AddHours(-7)));

        var notifier = new RecordingNotificationService { FailFirstCall = true };
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(2);
        uow.TransportRepo.CompletedIds.Should().BeEquivalentTo([failingTransportId, succeedingTransportId]);
        uow.ClearChangeTrackerCalls.Should().Be(1);
        uow.TransportRepo.ProcessedReminderIds.Should().ContainSingle().Which.Should().Be(succeedingTransportId);
        notifier.Batches.Should().ContainSingle();
        notifier.Batches[0].Recipients.Should().OnlyContain(r => r.RelatedTransportId == succeedingTransportId);

        // Next sweep retries the failed reminder cleanly without duplicating the succeeded ride's reminders
        var retryCount = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow.AddMinutes(5));

        retryCount.Should().Be(0);
        uow.TransportRepo.ProcessedReminderIds.Should().BeEquivalentTo([failingTransportId, succeedingTransportId]);
        notifier.Batches.Should().HaveCount(2);
        notifier.Batches[1].Recipients.Should().OnlyContain(r => r.RelatedTransportId == failingTransportId);
    }

    [Fact]
    public async Task CompleteDueRidesAsync_BroadcastsMatchStatusChangedToBothParticipants()
    {
        var transportId = Guid.NewGuid();
        var needId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var dueRide = new DueRideCompletionInfo(
            transportId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            driverId,
            "driver@rideshare.ee",
            "Marten Mägi",
            false,
            "Tallinn",
            "Tartu",
            FixedNow.AddHours(-7),
            needId,
            offerId);

        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(dueRide);
        var notifier = new RecordingNotificationService();
        var realtime = new RecordingRealtimeNotifier();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance, realtime);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(1);
        realtime.StatusEvents.Should().ContainSingle();
        var entry = realtime.StatusEvents[0];
        entry.Participants.Should().BeEquivalentTo([passengerId, driverId]);
        entry.Event.TransportId.Should().Be(transportId);
        entry.Event.TransportNeedId.Should().Be(needId);
        entry.Event.TransportOfferId.Should().Be(offerId);
        entry.Event.Status.Should().Be("Completed");
    }

    [Fact]
    public async Task CompleteDueRidesAsync_ExpiresOverdueSubmittedMatches_AndNotifiesSubmitterOnly()
    {
        var overdueId = Guid.NewGuid();
        var futureId = Guid.NewGuid();
        var needId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.OverdueSubmitted.Add(new OverdueSubmittedMatchInfo(
            overdueId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            passengerId,
            driverId,
            "Tallinn",
            "Tartu",
            FixedNow.AddMinutes(-5),
            needId,
            offerId));
        uow.TransportRepo.OverdueSubmitted.Add(new OverdueSubmittedMatchInfo(
            futureId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            passengerId,
            driverId,
            "Tallinn",
            "Pärnu",
            FixedNow.AddMinutes(90),
            needId,
            offerId));

        var notifier = new RecordingNotificationService();
        var realtime = new RecordingRealtimeNotifier();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance, realtime);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(1);
        uow.TransportRepo.ExpiredIds.Should().ContainSingle().Which.Should().Be(overdueId);
        realtime.StatusEvents.Should().ContainSingle();
        realtime.StatusEvents[0].Participants.Should().BeEquivalentTo([passengerId, driverId]);
        realtime.StatusEvents[0].Event.TransportId.Should().Be(overdueId);
        realtime.StatusEvents[0].Event.Status.Should().Be("Expired");

        notifier.Singles.Should().ContainSingle();
        notifier.Singles[0].RecipientUserId.Should().Be(passengerId);
        notifier.Singles[0].Type.Should().Be(ENotificationType.RideUpdated);
        notifier.Singles[0].RelatedTransportId.Should().Be(overdueId);
        notifier.Singles[0].LinkUrl.Should().Be("/my-schedule");
    }

    [Fact]
    public async Task CompleteDueRidesAsync_ExpiresSubmittedMatchesAtConfigurablePreDepartureCutoff()
    {
        var withinCutoffId = Guid.NewGuid();
        var beyondCutoffId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.OverdueSubmitted.Add(new OverdueSubmittedMatchInfo(
            withinCutoffId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            passengerId,
            driverId,
            "Tallinn",
            "Tartu",
            FixedNow.AddMinutes(45),
            Guid.NewGuid(),
            Guid.NewGuid()));
        uow.TransportRepo.OverdueSubmitted.Add(new OverdueSubmittedMatchInfo(
            beyondCutoffId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            passengerId,
            driverId,
            "Tallinn",
            "Pärnu",
            FixedNow.AddMinutes(75),
            Guid.NewGuid(),
            Guid.NewGuid()));

        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(
            uow,
            notifier,
            NullLogger<RideCompletionService>.Instance,
            pendingMatchTimingOptions: new PendingMatchTimingOptions
            {
                DecisionCutoff = TimeSpan.FromMinutes(60)
            });

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(1);
        uow.TransportRepo.ExpiredIds.Should().ContainSingle().Which.Should().Be(withinCutoffId);
        notifier.Singles.Should().ContainSingle();
        notifier.Singles[0].Body.Should().Contain("at least 1 hour before departure");

        // With a tighter 30m cutoff, the 75m match remains untouched while 20m expires
        var tightUow = new StubUnitOfWork();
        var tightExpiredId = Guid.NewGuid();
        tightUow.TransportRepo.OverdueSubmitted.Add(new OverdueSubmittedMatchInfo(
            tightExpiredId, passengerId, "p@test.ee", "P", false, passengerId, driverId, "A", "B", FixedNow.AddMinutes(20), Guid.NewGuid(), Guid.NewGuid()));
        tightUow.TransportRepo.OverdueSubmitted.Add(new OverdueSubmittedMatchInfo(
            beyondCutoffId, passengerId, "p@test.ee", "P", false, passengerId, driverId, "C", "D", FixedNow.AddMinutes(45), Guid.NewGuid(), Guid.NewGuid()));

        var tightNotifier = new RecordingNotificationService();
        var tightService = new RideCompletionService(
            tightUow,
            tightNotifier,
            NullLogger<RideCompletionService>.Instance,
            pendingMatchTimingOptions: new PendingMatchTimingOptions
            {
                DecisionCutoff = TimeSpan.FromMinutes(30)
            });

        var tightCount = await tightService.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);
        tightCount.Should().Be(1);
        tightUow.TransportRepo.ExpiredIds.Should().ContainSingle().Which.Should().Be(tightExpiredId);
        tightNotifier.Singles[0].Body.Should().Contain("30 minutes before departure");
    }

    [Fact]
    public async Task CompleteDueRidesAsync_IsIdempotent_WhenExpiredTransitionAlreadyOccurred()
    {
        var overdueId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.OverdueSubmitted.Add(new OverdueSubmittedMatchInfo(
            overdueId,
            driverId,
            "driver@rideshare.ee",
            "Marten Mägi",
            false,
            passengerId,
            driverId,
            "Tartu",
            "Narva",
            FixedNow.AddHours(-1),
            Guid.NewGuid(),
            Guid.NewGuid()));
        uow.TransportRepo.RejectTransitionIds.Add(overdueId);

        var notifier = new RecordingNotificationService();
        var realtime = new RecordingRealtimeNotifier();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance, realtime);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(0);
        notifier.Singles.Should().BeEmpty();
        realtime.StatusEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task CompleteDueRidesAsync_WhenConcurrentSweepOverlapsPendingRetry_EmitsAtMostOnce()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var dueRide = new DueRideCompletionInfo(
            transportId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            driverId,
            "driver@rideshare.ee",
            "Marten Mägi",
            false,
            "Tallinn",
            "Tartu",
            FixedNow.AddHours(-7));

        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(dueRide);
        uow.TransportRepo.CompletedIds.Add(transportId);

        var firstSendEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstSend = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var notifier = new RecordingNotificationService
        {
            OnFirstNotifyManyAsync = async () =>
            {
                firstSendEntered.TrySetResult();
                await releaseFirstSend.Task;
            }
        };

        var service1 = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);
        var service2 = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        var sweep1Task = service1.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);
        await firstSendEntered.Task;

        // Overlapping sweep while Sweep 1 is mid-delivery must not double-claim or emit duplicates
        var sweep2Count = await service2.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow.AddSeconds(10));
        sweep2Count.Should().Be(0);
        notifier.Batches.Should().BeEmpty();

        releaseFirstSend.SetResult();
        var sweep1Count = await sweep1Task;
        sweep1Count.Should().Be(0);

        uow.TransportRepo.ProcessedReminderIds.Should().ContainSingle().Which.Should().Be(transportId);
        notifier.Batches.Should().ContainSingle();
        notifier.Batches[0].Recipients.Select(r => r.RecipientUserId).Should().BeEquivalentTo([passengerId, driverId]);
    }

    [Fact]
    public async Task CompleteDueRidesAsync_WhenClaimLeaseExpires_ReclaimsAndRetriesPendingReminder()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(new DueRideCompletionInfo(
            transportId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            driverId,
            "driver@rideshare.ee",
            "Marten Mägi",
            false,
            "Tallinn",
            "Tartu",
            FixedNow.AddHours(-7)));
        uow.TransportRepo.CompletedIds.Add(transportId);
        uow.TransportRepo.ClaimedUntilByTransport[transportId] = FixedNow.AddMinutes(2);

        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        // Active lease blocks immediate retry
        await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow.AddMinutes(1));
        notifier.Batches.Should().BeEmpty();
        uow.TransportRepo.ProcessedReminderIds.Should().BeEmpty();

        // Once lease expires, sweep reclaims and sends reminders
        await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow.AddMinutes(2));
        notifier.Batches.Should().ContainSingle();
        uow.TransportRepo.ProcessedReminderIds.Should().ContainSingle().Which.Should().Be(transportId);
        uow.TransportRepo.ClaimedUntilByTransport.Should().NotContainKey(transportId);
    }

    [Fact]
    public async Task CompleteDueRidesAsync_PublishesExpiredWindowReviews()
    {
        var uow = new StubUnitOfWork();
        uow.ReviewRepo.PublishReturnCount = 3;
        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(0);
        uow.ReviewRepo.PublishCalls.Should().ContainSingle();
        uow.ReviewRepo.PublishCalls[0].WindowCutoffUtc.Should().Be(FixedNow.AddDays(-14));
        uow.ReviewRepo.PublishCalls[0].PublishedAtUtc.Should().Be(FixedNow);
        uow.ReviewRepo.PublishCalls[0].BatchSize.Should().Be(100);
    }

    [Fact]
    public async Task CompleteDueRidesAsync_WhenPublishExpiredWindowReviewsFails_ClearsChangeTrackerWithoutThrowing()
    {
        var uow = new StubUnitOfWork();
        uow.ReviewRepo.ThrowOnPublish = true;
        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(0);
        uow.ClearChangeTrackerCalls.Should().Be(1);
    }

    [Fact]
    public async Task CompleteDueRidesAsync_ClearsCompletedOfferLiveLocationAndSweepsExpiredLiveLocations()
    {
        var transportId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(new DueRideCompletionInfo(
            transportId,
            Guid.NewGuid(),
            "p@test.ee",
            "P",
            false,
            Guid.NewGuid(),
            "d@test.ee",
            "D",
            false,
            "Tallinn",
            "Tartu",
            FixedNow.AddHours(-7),
            TransportNeedId: Guid.NewGuid(),
            TransportOfferId: offerId));

        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        var count = await service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow);

        count.Should().Be(1);
        uow.TransportOfferRepo.ClearedOfferIds.Should().ContainSingle().Which.Should().Be(offerId);
        uow.TransportOfferRepo.ExpiredSweepTimestamps.Should().ContainSingle().Which.Should().Be(FixedNow);
    }

    [Fact]
    public async Task CompleteDueRidesAsync_WhenCancelledAfterTryMarkAsCompleted_CompletesPostCommitCleanupBroadcastAndReviewReminders()
    {
        var transportId = Guid.NewGuid();
        var needId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(new DueRideCompletionInfo(
            transportId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            driverId,
            "driver@rideshare.ee",
            "Marten Mägi",
            false,
            "Tallinn",
            "Tartu",
            FixedNow.AddHours(-7),
            needId,
            offerId));

        using var cts = new CancellationTokenSource();
        uow.TransportRepo.OnCompletedCommitted = _ => cts.Cancel();

        var notifier = new RecordingNotificationService();
        var realtime = new RecordingRealtimeNotifier();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance, realtime);

        var act = () => service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        uow.TransportRepo.CompletedIds.Should().ContainSingle().Which.Should().Be(transportId);
        uow.TripShareRepo.ExpiredTransportIds.Should().ContainSingle().Which.Should().Be(transportId);
        uow.SaveChangesCalls.Should().Be(1);
        uow.TransportOfferRepo.ClearedOfferIds.Should().ContainSingle().Which.Should().Be(offerId);
        realtime.StatusEvents.Should().ContainSingle();
        realtime.StatusEvents[0].Participants.Should().BeEquivalentTo([passengerId, driverId]);
        realtime.StatusEvents[0].Event.TransportId.Should().Be(transportId);
        realtime.StatusEvents[0].Event.Status.Should().Be(ETransportStatus.Completed.ToString());
        notifier.Batches.Should().ContainSingle();
        notifier.Batches[0].Type.Should().Be(ENotificationType.ReviewReminder);
        notifier.Batches[0].Recipients.Select(r => r.RecipientUserId).Should().BeEquivalentTo([passengerId, driverId]);
        uow.TransportRepo.ProcessedReminderIds.Should().ContainSingle().Which.Should().Be(transportId);
        uow.TransportRepo.ClaimedUntilByTransport.Should().NotContainKey(transportId);
    }

    [Fact]
    public async Task CompleteDueRidesAsync_WhenCancelledAfterTryMarkAsExpired_CompletesBroadcastAndExpirationNotification()
    {
        var overdueId = Guid.NewGuid();
        var needId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.OverdueSubmitted.Add(new OverdueSubmittedMatchInfo(
            overdueId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            passengerId,
            driverId,
            "Tallinn",
            "Tartu",
            FixedNow.AddMinutes(-5),
            needId,
            offerId));

        using var cts = new CancellationTokenSource();
        uow.TransportRepo.OnExpiredCommitted = _ => cts.Cancel();

        var notifier = new RecordingNotificationService();
        var realtime = new RecordingRealtimeNotifier();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance, realtime);

        var act = () => service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        uow.TransportRepo.ExpiredIds.Should().ContainSingle().Which.Should().Be(overdueId);
        realtime.StatusEvents.Should().ContainSingle();
        realtime.StatusEvents[0].Participants.Should().BeEquivalentTo([passengerId, driverId]);
        realtime.StatusEvents[0].Event.TransportId.Should().Be(overdueId);
        realtime.StatusEvents[0].Event.Status.Should().Be(ETransportStatus.Expired.ToString());
        notifier.Singles.Should().ContainSingle();
        notifier.Singles[0].RecipientUserId.Should().Be(passengerId);
        notifier.Singles[0].Type.Should().Be(ENotificationType.RideUpdated);
        notifier.Singles[0].RelatedTransportId.Should().Be(overdueId);
    }

    [Fact]
    public async Task CompleteDueRidesAsync_WhenCancelledAfterTryClaimReviewReminders_CompletesReviewReminderDispatchAndFinalization()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.DueRides.Add(new DueRideCompletionInfo(
            transportId,
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            false,
            driverId,
            "driver@rideshare.ee",
            "Marten Mägi",
            false,
            "Tallinn",
            "Tartu",
            FixedNow.AddHours(-7)));
        uow.TransportRepo.CompletedIds.Add(transportId);

        using var cts = new CancellationTokenSource();
        uow.TransportRepo.OnReviewRemindersClaimed = _ => cts.Cancel();

        var notifier = new RecordingNotificationService();
        var service = new RideCompletionService(uow, notifier, NullLogger<RideCompletionService>.Instance);

        var act = () => service.CompleteDueRidesAsync(TimeSpan.FromHours(6), 100, FixedNow, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        notifier.Batches.Should().ContainSingle();
        notifier.Batches[0].Type.Should().Be(ENotificationType.ReviewReminder);
        notifier.Batches[0].Recipients.Select(r => r.RecipientUserId).Should().BeEquivalentTo([passengerId, driverId]);
        uow.TransportRepo.ProcessedReminderIds.Should().ContainSingle().Which.Should().Be(transportId);
        uow.TransportRepo.ClaimedUntilByTransport.Should().NotContainKey(transportId);
    }

    private sealed class RecordingRealtimeNotifier : IRealtimeNotifier
    {
        public List<(IReadOnlyCollection<Guid> Participants, MatchStatusChangedEvent Event)> StatusEvents { get; } = [];

        public Task NotifyChatMessageReceivedAsync(Guid transportId, ChatMessageModel message, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyNotificationCreatedAsync(Guid recipientUserId, NotificationModel notification, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyMatchStatusChangedAsync(IReadOnlyCollection<Guid> participantUserIds, MatchStatusChangedEvent matchStatusChanged, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StatusEvents.Add((participantUserIds, matchStatusChanged));
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingNotificationService : INotificationService
    {
        public bool FailFirstCall { get; set; }
        public Func<Task>? OnFirstNotifyManyAsync { get; set; }
        private int _calls;
        public List<(ENotificationType Type, IReadOnlyList<NotificationRecipientPayload> Recipients)> Batches { get; } = [];
        public List<(Guid RecipientUserId, ENotificationType Type, string Title, string Body, string? LinkUrl, Guid? RelatedTransportId)> Singles { get; } = [];

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Singles.Add((recipientUserId, type, title, body, linkUrl, relatedTransportId));
            return Task.CompletedTask;
        }

        public async Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var callNumber = Interlocked.Increment(ref _calls);
            if (callNumber == 1 && OnFirstNotifyManyAsync != null)
            {
                await OnFirstNotifyManyAsync();
            }

            if (FailFirstCall && callNumber == 1)
            {
                throw new InvalidOperationException("Simulated transient failure.");
            }

            lock (Batches)
            {
                Batches.Add((type, recipients));
            }
        }
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public StubTransportRepository TransportRepo { get; } = new();
        public StubTransportOfferRepository TransportOfferRepo { get; } = new();
        public StubNotificationRepository NotificationRepo { get; } = new();
        public StubReviewRepository ReviewRepo { get; } = new();
        public StubTripShareRepository TripShareRepo { get; } = new();

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => TransportOfferRepo;
        public ITransportRepository Transports => TransportRepo;
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => NotificationRepo;
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => TripShareRepo;
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => ReviewRepo;
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();
        public int ClearChangeTrackerCalls { get; private set; }
        public int SaveChangesCalls { get; private set; }
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() => ClearChangeTrackerCalls++;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SaveChangesCalls++;
            return Task.FromResult(0);
        }
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) =>
            action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull =>
            action(cancellationToken);
    }

    private sealed class StubTransportRepository : ITransportRepository
    {
        public List<DueRideCompletionInfo> DueRides { get; } = [];
        public HashSet<Guid> RejectTransitionIds { get; } = [];
        public List<Guid> CompletedIds { get; } = [];
        public DateTime? LastCutoffUtc { get; private set; }
        public Action<Guid>? OnCompletedCommitted { get; set; }
        public Action<Guid>? OnExpiredCommitted { get; set; }
        public Action<Guid>? OnReviewRemindersClaimed { get; set; }

        public Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(
            DateTime cutoffUtc,
            int batchSize,
            CancellationToken cancellationToken = default)
        {
            LastCutoffUtc = cutoffUtc;
            IReadOnlyList<DueRideCompletionInfo> result = DueRides
                .Where(r => r.StartAtUtc <= cutoffUtc && !CompletedIds.Contains(r.TransportId))
                .Take(batchSize)
                .ToList();
            return Task.FromResult(result);
        }

        public Task<bool> TryMarkAsCompletedAsync(
            Guid transportId,
            DateTime completedAtUtc,
            CancellationToken cancellationToken = default) =>
            TryMarkAsCompletedAsync(transportId, completedAtUtc, reviewRemindersClaimedUntilUtc: null, cancellationToken);

        public Task<bool> TryMarkAsCompletedAsync(
            Guid transportId,
            DateTime completedAtUtc,
            DateTime? reviewRemindersClaimedUntilUtc,
            CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                if (RejectTransitionIds.Contains(transportId) || CompletedIds.Contains(transportId))
                {
                    return Task.FromResult(false);
                }

                CompletedIds.Add(transportId);
                if (reviewRemindersClaimedUntilUtc.HasValue)
                {
                    ClaimedUntilByTransport[transportId] = reviewRemindersClaimedUntilUtc.Value;
                }

                OnCompletedCommitted?.Invoke(transportId);
                return Task.FromResult(true);
            }
        }

        public List<OverdueSubmittedMatchInfo> OverdueSubmitted { get; } = [];
        public List<Guid> ExpiredIds { get; } = [];
        public HashSet<Guid> ProcessedReminderIds { get; } = [];
        public Dictionary<Guid, DateTime> ClaimedUntilByTransport { get; } = [];
        private readonly object _reminderSync = new();

        public Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(Guid transportId, CancellationToken cancellationToken = default) =>
            Task.FromResult<DueRideCompletionInfo?>(DueRides.FirstOrDefault(r => r.TransportId == transportId));

        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(int batchSize, CancellationToken cancellationToken = default) =>
            GetPendingReviewRemindersAsync(DateTime.UtcNow, batchSize, cancellationToken);

        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                IReadOnlyList<DueRideCompletionInfo> result = DueRides
                    .Where(r => CompletedIds.Contains(r.TransportId)
                                && !ProcessedReminderIds.Contains(r.TransportId)
                                && (!ClaimedUntilByTransport.TryGetValue(r.TransportId, out var claimedUntil) || claimedUntil <= utcNow))
                    .Take(batchSize)
                    .ToList();
                return Task.FromResult(result);
            }
        }

        public Task<bool> TryClaimReviewRemindersAsync(Guid transportId, DateTime utcNow, DateTime leaseUntilUtc, CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                if (!CompletedIds.Contains(transportId)
                    || ProcessedReminderIds.Contains(transportId)
                    || (ClaimedUntilByTransport.TryGetValue(transportId, out var claimedUntil) && claimedUntil > utcNow))
                {
                    return Task.FromResult(false);
                }

                ClaimedUntilByTransport[transportId] = leaseUntilUtc;
                OnReviewRemindersClaimed?.Invoke(transportId);
                return Task.FromResult(true);
            }
        }

        public Task ReleaseReviewRemindersClaimAsync(Guid transportId, CancellationToken cancellationToken = default)
        {
            lock (_reminderSync)
            {
                if (!ProcessedReminderIds.Contains(transportId))
                {
                    ClaimedUntilByTransport.Remove(transportId);
                }
            }

            return Task.CompletedTask;
        }

        public Task MarkReviewRemindersProcessedAsync(Guid transportId, DateTime processedAtUtc, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_reminderSync)
            {
                ProcessedReminderIds.Add(transportId);
                ClaimedUntilByTransport.Remove(transportId);
            }

            return Task.CompletedTask;
        }

        public Task<bool> TryReportNoShowAsync(Transport transport, ETransportStatus expectedStatus, Guid reportedByUserId, DateTime reportedAtUtc, string? reason, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ConversationsResponse> GetConversationsPagedAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(
            DateTime utcNow,
            int batchSize,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<OverdueSubmittedMatchInfo> result = OverdueSubmitted
                .Where(m => m.StartAtUtc <= utcNow && !ExpiredIds.Contains(m.TransportId))
                .Take(batchSize)
                .ToList();
            return Task.FromResult(result);
        }

        public Task<bool> TryMarkAsExpiredAsync(
            Guid transportId,
            DateTime expiredAtUtc,
            CancellationToken cancellationToken = default)
        {
            if (RejectTransitionIds.Contains(transportId) || ExpiredIds.Contains(transportId))
            {
                return Task.FromResult(false);
            }

            ExpiredIds.Add(transportId);
            OnExpiredCommitted?.Invoke(transportId);
            return Task.FromResult(true);
        }

        public Task<int> GetNoShowCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Identity.UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<RideShare.Application.DTOs.Common.PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = RideShare.Application.DTOs.Common.PaginationParams.DefaultPage, int pageSize = RideShare.Application.DTOs.Common.PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Common.PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = RideShare.Application.DTOs.Common.PaginationParams.DefaultPage, int pageSize = RideShare.Application.DTOs.Common.PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportMatchModel?> GetMatchDtoByIdAsync(Guid id, Guid viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryTransitionDecisionStatusAsync(Transport transport, ETransportStatus expectedStatus, ETransportStatus newStatus, string? cancellationReason = null, DateTime? respondedAtUtc = null, Guid? cancelledByUserId = null, DateTime? cancelledAtUtc = null, bool? isLateCancellation = null, bool? wasAccepted = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Common.PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetCompletedRidesCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Transport Add(Transport transport) => throw new NotSupportedException();

        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException();
        }
    }

    private sealed class StubTripShareRepository : ITripShareRepository
    {
        public List<Guid> ExpiredTransportIds { get; } = [];

        public Task<TripShare?> GetActiveByTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<TripShare?>(null);
        public Task<PublicTripShareModel?> GetPublicByTokenAsync(string token, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<PublicTripShareModel?>(null);
        public Task<int> RevokeActiveForTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ExpireActiveForTransportsAsync(IReadOnlyCollection<Guid> transportIds, DateTime maxExpiresAtUtc, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExpiredTransportIds.AddRange(transportIds);
            return Task.FromResult(transportIds.Count);
        }
        public TripShare Add(TripShare share) => share;
    }

    private sealed class StubTransportOfferRepository : ITransportOfferRepository
    {
        public List<Guid> ClearedOfferIds { get; } = [];
        public List<DateTime> ExpiredSweepTimestamps { get; } = [];

        public Task<int> ClearLiveLocationIfNoAcceptedMatchesAsync(
            IReadOnlyCollection<Guid> offerIds,
            DateTime modifiedAtUtc,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ClearedOfferIds.AddRange(offerIds);
            return Task.FromResult(offerIds.Count);
        }

        public Task<int> ClearExpiredLiveLocationsAsync(
            DateTime utcNow,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExpiredSweepTimestamps.Add(utcNow);
            return Task.FromResult(0);
        }

        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(TransportOffer offer, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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

    private sealed class StubNotificationRepository : INotificationRepository
    {
        public Dictionary<Guid, HashSet<Guid>> NotifiedByTransport { get; } = [];

        public Task<HashSet<Guid>> GetNotifiedUserIdsForTransportAsync(
            Guid transportId,
            Guid passengerUserId,
            Guid driverUserId,
            ENotificationType type,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                NotifiedByTransport.TryGetValue(transportId, out var set)
                    ? set
                    : []);
        }

        public Task<RideShare.Application.DTOs.Common.PagedResult<NotificationModel>> GetForUserAsync(Guid userId, int page, int pageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Notification?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> MarkAllAsReadAsync(Guid userId, DateTime readAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationRecipientInfo?> GetRecipientInfoAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, string?>> GetPreferredLocalesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Notification Add(Notification notification) => throw new NotSupportedException();
    }

    private sealed class StubReviewRepository : IReviewRepository
    {
        public Dictionary<Guid, HashSet<Guid>> ReviewersByTransport { get; } = [];
        public List<(DateTime WindowCutoffUtc, DateTime PublishedAtUtc, int BatchSize)> PublishCalls { get; } = [];
        public int PublishReturnCount { get; set; }
        public bool ThrowOnPublish { get; set; }

        public Task<int> PublishExpiredWindowReviewsAsync(
            DateTime windowCutoffUtc,
            DateTime publishedAtUtc,
            int batchSize,
            CancellationToken cancellationToken = default)
        {
            if (ThrowOnPublish)
            {
                throw new InvalidOperationException("Simulated publish failure.");
            }

            PublishCalls.Add((windowCutoffUtc, publishedAtUtc, batchSize));
            var count = PublishReturnCount;
            PublishReturnCount = 0;
            return Task.FromResult(count);
        }

        public Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(Guid transportId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                ReviewersByTransport.TryGetValue(transportId, out var set)
                    ? set
                    : []);
        }

        public Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserRatingSummaryModel> GetSummaryForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<ReviewModel>> GetPagedForUserAsync(Guid revieweeUserId, int page, int pageSize, bool includeReviewerLastName = false, ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid revieweeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Review Add(Review review) => throw new NotSupportedException();
    }
}