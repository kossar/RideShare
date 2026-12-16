using System.Globalization;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Notification;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class DepartureReminderAndCalendarTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void DepartureReminderSchedule_ParsesDefaultCustomAndEmptyCorrectly()
    {
        DepartureReminderSchedule.Parse(null).Should().Equal([1440, 60]);
        DepartureReminderSchedule.Parse(string.Empty).Should().BeEmpty();
        DepartureReminderSchedule.Parse("30, 1440, 180, 60, 180")
            .Should().Equal([1440, 180, 60, 30]);
        DepartureReminderSchedule.Serialize([15, 180, 60, 180])
            .Should().Be("180,60,15");
        DepartureReminderSchedule.Serialize([])
            .Should().BeEmpty();
    }

    [Fact]
    public void DepartureReminderSchedule_GetDueLeadMinutes_SelectsAppropriateWindowsWithoutStaleFires()
    {
        IReadOnlyList<int> defaults = [1440, 60];

        // 25h out -> nothing due
        DepartureReminderSchedule.GetDueLeadMinutes(defaults, FixedNow.AddHours(25), FixedNow)
            .Should().BeEmpty();

        // 23h 50m out -> 24h reminder due
        DepartureReminderSchedule.GetDueLeadMinutes(defaults, FixedNow.AddHours(23).AddMinutes(50), FixedNow)
            .Should().Equal([1440]);

        // 2h out (e.g. ride accepted late) -> 24h skipped as stale, 1h not due yet
        DepartureReminderSchedule.GetDueLeadMinutes(defaults, FixedNow.AddHours(2), FixedNow)
            .Should().BeEmpty();

        // 45m out -> 1h reminder due
        DepartureReminderSchedule.GetDueLeadMinutes(defaults, FixedNow.AddMinutes(45), FixedNow)
            .Should().Equal([60]);

        // Custom schedule [2880, 180, 60, 15] at 12m out -> only 15m reminder fires
        IReadOnlyList<int> custom = [2880, 180, 60, 15];
        DepartureReminderSchedule.GetDueLeadMinutes(custom, FixedNow.AddMinutes(12), FixedNow)
            .Should().Equal([15]);

        // Custom schedule [2880, 180, 60, 15] at 2h 45m out -> 180m fires
        DepartureReminderSchedule.GetDueLeadMinutes(custom, FixedNow.AddMinutes(165), FixedNow)
            .Should().Equal([180]);
    }

    [Fact]
    public void UpdatePreferencesValidator_ValidatesDepartureReminderMinutes()
    {
        var validator = new UpdateNotificationPreferencesRequestValidator();

        var valid = validator.Validate(new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = "DepartureReminder",
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [2880, 1440, 180, 60, 15]
        });
        valid.IsValid.Should().BeTrue();

        var duplicate = validator.Validate(new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = "DepartureReminder",
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [60, 60]
        });
        duplicate.IsValid.Should().BeFalse();

        var outOfRange = validator.Validate(new UpdateNotificationPreferencesRequest
        {
            Preferences =
            [
                new NotificationPreferenceItemRequest
                {
                    Type = "DepartureReminder",
                    EmailEnabled = true,
                    PushEnabled = true,
                    InAppEnabled = true
                }
            ],
            DepartureReminderMinutes = [0, 20000]
        });
        outOfRange.IsValid.Should().BeFalse();
    }

    [Fact]
    public void NotificationLocalizer_RendersDepartureReminderInEnglishAndEstonian()
    {
        var startAt = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var template = new NotificationTemplate(
            NotificationContentKey.DepartureReminder,
            new Dictionary<string, string>
            {
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu",
                ["startAtUtc"] = startAt.ToString("O", CultureInfo.InvariantCulture),
                ["leadMinutes"] = "180",
                ["counterpartName"] = "Jaan Tamm"
            });

        var en = NotificationLocalizer.Render(template, "en-GB");
        en.Title.Should().Contain("3 hours").And.Contain("Tallinn → Tartu");
        en.Body.Should().Contain("3 hours").And.Contain("Jaan Tamm");

        var et = NotificationLocalizer.Render(template, "et-EE");
        et.Title.Should().Contain("3 tunni").And.Contain("Tallinn → Tartu");
        et.Body.Should().Contain("3 tunni pärast").And.Contain("Jaan Tamm");
    }

    [Fact]
    public void NotificationLocalizer_Renders24HourDepartureReminderWithAttendanceConfirmationPrompt_InEnglishAndEstonian()
    {
        var startAt = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var template = new NotificationTemplate(
            NotificationContentKey.DepartureReminder,
            new Dictionary<string, string>
            {
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu",
                ["startAtUtc"] = startAt.ToString("O", CultureInfo.InvariantCulture),
                ["leadMinutes"] = "1440",
                ["counterpartName"] = "Jaan Tamm"
            });

        var en = NotificationLocalizer.Render(template, "en-GB");
        en.Title.Should().Contain("Confirm your ride").And.Contain("24 hours").And.Contain("Tallinn → Tartu");
        en.Body.Should().Contain("confirm your attendance").And.Contain("cancel early").And.Contain("My Schedule");

        var et = NotificationLocalizer.Render(template, "et-EE");
        et.Title.Should().Contain("Kinnita osalemine").And.Contain("24 tunni").And.Contain("Tallinn → Tartu");
        et.Body.Should().Contain("Kinnita oma osalemine").And.Contain("tühista varakult").And.Contain("Minu graafik");
    }

    [Fact]
    public void IcsCalendarBuilder_ProducesValidRfc5545ContentWithCrlfEscapingAndLineFolding()
    {
        var transportId = Guid.NewGuid();
        var duration = IcsCalendarBuilder.EstimateDurationMinutes(59.437, 24.7536, 58.378, 26.729);
        duration.Should().BeGreaterThan(60);

        IcsCalendarBuilder.EstimateDurationMinutes(null, null, null, null).Should().Be(60);

        var bytes = IcsCalendarBuilder.BuildRideCalendarBytes(new CalendarRideDetails(
            transportId,
            "Tallinn",
            "Viru 1; kesklinn, Harju",
            "Tartu",
            "Raekoja plats 1",
            FixedNow.AddDays(2),
            duration,
            "Passenger",
            "Jaan Tamm",
            "Skoda Octavia (123ABC)",
            "https://rideshare.ee/transportoffers/abc-123",
            FixedNow));

        var ics = Encoding.UTF8.GetString(bytes);
        ics.Should().Contain("\r\n");
        ics.Should().StartWith("BEGIN:VCALENDAR\r\n");
        ics.Should().Contain("VERSION:2.0\r\n");
        ics.Should().Contain("BEGIN:VEVENT\r\n");
        ics.Should().Contain($"UID:rideshare-transport-{transportId:D}@rideshare.ee\r\n");
        ics.Should().Contain("DTSTART:20261217T100000Z\r\n");
        ics.Should().Contain("STATUS:CONFIRMED\r\n");
        ics.Should().Contain("Viru 1\\; kesklinn\\, Harju");
        ics.Should().Contain("END:VEVENT\r\nEND:VCALENDAR\r\n");

        // Every unfolded physical line must stay <= 75 UTF-8 octets
        var physicalLines = ics.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in physicalLines)
        {
            Encoding.UTF8.GetByteCount(line).Should().BeLessThanOrEqualTo(75);
        }
    }

    [Fact]
    public async Task SendDueRemindersAsync_PaginatesWithKeysetCursorBeyondFirstBatch()
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var sharedStartAt = FixedNow.AddHours(23).AddMinutes(50);
        var idA = new Guid("00000000-0000-0000-0000-000000000001");
        var idB = new Guid("00000000-0000-0000-0000-000000000002");
        var idC = new Guid("00000000-0000-0000-0000-000000000003");
        var idD = new Guid("00000000-0000-0000-0000-000000000004");
        var idE = new Guid("00000000-0000-0000-0000-000000000005");
        var idF = new Guid("00000000-0000-0000-0000-000000000006");

        var uow = new StubUnitOfWork();
        // Batch 1 (batchSize=2): idA (already notified) + idB (due, shares timestamp with idC across boundary)
        uow.TransportRepo.Candidates.AddRange([
            CreateCandidate(idA, FixedNow.AddMinutes(45), passengerId, driverId),
            CreateCandidate(idB, sharedStartAt, passengerId, driverId),
            CreateCandidate(idC, sharedStartAt, passengerId, driverId),
            CreateCandidate(idD, FixedNow.AddHours(23).AddMinutes(55), passengerId, driverId),
            CreateCandidate(idE, FixedNow.AddHours(23).AddMinutes(58), passengerId, driverId),
            CreateCandidate(idF, FixedNow.AddHours(5), passengerId, driverId)
        ]);
        uow.ReminderLogRepo.SeedSent(idA, passengerId, 60, FixedNow.AddMinutes(45));
        uow.ReminderLogRepo.SeedSent(idA, driverId, 60, FixedNow.AddMinutes(45));

        var notifier = new RecordingNotificationService();
        var service = new DepartureReminderService(uow, notifier, NullLogger<DepartureReminderService>.Instance);

        var dispatched = await service.SendDueRemindersAsync(batchSize: 2, utcNow: FixedNow);

        // idB, idC, idD, idE each notify both passenger and driver => 8 notifications
        dispatched.Should().Be(8);
        uow.TransportRepo.QueryCursors.Should().Equal(
            (null, null),
            (FixedNow.AddHours(5), idF),
            (sharedStartAt, idC),
            (FixedNow.AddHours(23).AddMinutes(58), idE));

        notifier.DispatchedTransportIds.Should().BeEquivalentTo([idB, idB, idC, idC, idD, idD, idE, idE]);

        var secondSweep = await service.SendDueRemindersAsync(batchSize: 2, utcNow: FixedNow);
        secondSweep.Should().Be(0);
    }

    [Fact]
    public async Task SendDueRemindersAsync_GuardsAgainstStalledCursorAndEnforcesMaxBatchesPerSweep()
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        // Case 1: Repository stub ignores cursor and keeps returning the exact same batch
        var stalledUow = new StubUnitOfWork { IgnoreCursor = true };
        stalledUow.TransportRepo.Candidates.AddRange([
            CreateCandidate(Guid.NewGuid(), FixedNow.AddMinutes(45), passengerId, driverId),
            CreateCandidate(Guid.NewGuid(), FixedNow.AddMinutes(50), passengerId, driverId)
        ]);
        var stalledNotifier = new RecordingNotificationService();
        var stalledService = new DepartureReminderService(stalledUow, stalledNotifier, NullLogger<DepartureReminderService>.Instance);

        var stalledCount = await stalledService.SendDueRemindersAsync(batchSize: 2, utcNow: FixedNow);

        stalledCount.Should().Be(4);
        stalledUow.TransportRepo.QueryCursors.Should().HaveCount(2);

        // Case 2: More than MaxBatchesPerSweep (100) batches exist when batchSize=1
        var boundedUow = new StubUnitOfWork();
        for (var i = 1; i <= 105; i++)
        {
            boundedUow.TransportRepo.Candidates.Add(
                CreateCandidate(Guid.NewGuid(), FixedNow.AddHours(23).AddSeconds(i), passengerId, driverId));
        }

        var boundedNotifier = new RecordingNotificationService();
        var boundedService = new DepartureReminderService(boundedUow, boundedNotifier, NullLogger<DepartureReminderService>.Instance);

        var boundedCount = await boundedService.SendDueRemindersAsync(batchSize: 1, utcNow: FixedNow);

        boundedUow.TransportRepo.QueryCursors.Should().HaveCount(100);
        boundedCount.Should().Be(200);
    }

    [Fact]
    public async Task SendDueRemindersAsync_CompletesClaimedReminderWithNoneTokenAndStopsBeforeNextClaim_WhenCancelledAfterClaim()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.Candidates.Add(
            CreateCandidate(transportId, FixedNow.AddMinutes(45), passengerId, driverId));

        using var cts = new CancellationTokenSource();
        uow.ReminderLogRepo.OnClaimRecorded = _ => cts.Cancel();

        var notifier = new RecordingNotificationService();
        var service = new DepartureReminderService(uow, notifier, NullLogger<DepartureReminderService>.Instance);

        var act = () => service.SendDueRemindersAsync(batchSize: 10, utcNow: FixedNow, cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        // The already-claimed passenger reminder completed with CancellationToken.None,
        // and the subsequent driver claim was skipped before TryRecordSentAsync.
        notifier.ObservedCancellationTokens.Should().Equal([CancellationToken.None]);
        notifier.DispatchedRecipients.Should().Equal([(transportId, passengerId)]);
        uow.ReminderLogRepo.RecordedLogs.Should().ContainSingle(l =>
            l.TransportId == transportId && l.UserId == passengerId);

        // A follow-up sweep sends only the remaining driver reminder without duplicating passenger.
        uow.ReminderLogRepo.OnClaimRecorded = null;
        var followUpDispatched = await service.SendDueRemindersAsync(batchSize: 10, utcNow: FixedNow);
        followUpDispatched.Should().Be(1);
        notifier.DispatchedRecipients.Should().Equal([
            (transportId, passengerId),
            (transportId, driverId)
        ]);
    }

    [Fact]
    public async Task SendDueRemindersAsync_ReleasesClaim_WhenCancelledDuringNotifyManyTemplatedAsyncWithoutSending()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.Candidates.Add(
            CreateCandidate(transportId, FixedNow.AddMinutes(45), passengerId, driverId));

        using var cts = new CancellationTokenSource();
        var notifier = new RecordingNotificationService
        {
            OnNotifyManyTemplated = (_, _, _) =>
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            }
        };
        var service = new DepartureReminderService(uow, notifier, NullLogger<DepartureReminderService>.Instance);

        var act = () => service.SendDueRemindersAsync(batchSize: 10, utcNow: FixedNow, cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        uow.ClearChangeTrackerCalls.Should().Be(1);
        uow.ReminderLogRepo.DeletedLogIds.Should().HaveCount(1);
        uow.ReminderLogRepo.RecordedLogs.Should().BeEmpty();
        notifier.DispatchedRecipients.Should().BeEmpty();

        // Next sweep must not be suppressed by an orphaned DepartureReminderLog row.
        notifier.OnNotifyManyTemplated = null;
        var retryDispatched = await service.SendDueRemindersAsync(batchSize: 10, utcNow: FixedNow);
        retryDispatched.Should().Be(2);
        notifier.DispatchedRecipients.Should().Equal([
            (transportId, passengerId),
            (transportId, driverId)
        ]);
    }

    [Fact]
    public async Task SendDueRemindersAsync_DispatchesIdempotentPendingMatchTriageReminder_OncePerListingWithNeedsActionLink()
    {
        var ownerId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var needId = Guid.NewGuid();
        var m1 = new Guid("00000000-0000-0000-0000-000000000011");
        var m2 = new Guid("00000000-0000-0000-0000-000000000012");
        var mTooEarly = new Guid("00000000-0000-0000-0000-000000000013");
        var mPastCutoff = new Guid("00000000-0000-0000-0000-000000000014");
        var mNeedAd = new Guid("00000000-0000-0000-0000-000000000015");

        var uow = new StubUnitOfWork();
        // Two Submitted matches on same offer within 6h window and before 60m cutoff -> 1 combined triage reminder
        uow.TransportRepo.PendingCandidates.AddRange([
            CreatePendingCandidate(m1, offerId, isNeedAd: false, FixedNow.AddHours(4), ownerId, preferredLocale: "en-GB"),
            CreatePendingCandidate(m2, offerId, isNeedAd: false, FixedNow.AddHours(4), ownerId, preferredLocale: "en-GB"),
            // Outside 6h window (7h out) -> not sent
            CreatePendingCandidate(mTooEarly, Guid.NewGuid(), isNeedAd: false, FixedNow.AddHours(7), ownerId),
            // Inside 60m cutoff (45m out) -> not sent (handled by pre-departure expiry)
            CreatePendingCandidate(mPastCutoff, Guid.NewGuid(), isNeedAd: false, FixedNow.AddMinutes(45), ownerId),
            // Separate Need listing within 6h window -> 1 triage reminder
            CreatePendingCandidate(mNeedAd, needId, isNeedAd: true, FixedNow.AddHours(2), ownerId, preferredLocale: "et")
        ]);
        uow.ReminderLogRepo.TrackListing(m1, offerId, isNeedAd: false);
        uow.ReminderLogRepo.TrackListing(m2, offerId, isNeedAd: false);
        uow.ReminderLogRepo.TrackListing(mNeedAd, needId, isNeedAd: true);

        var notifier = new RecordingNotificationService();
        var service = new DepartureReminderService(uow, notifier, NullLogger<DepartureReminderService>.Instance);

        var firstSweep = await service.SendDueRemindersAsync(batchSize: 10, utcNow: FixedNow);

        firstSweep.Should().Be(2);
        notifier.DispatchedPayloads.Should().HaveCount(2);
        notifier.DispatchedPayloads.Should().OnlyContain(p =>
            p.LinkUrl == "/my-schedule?tab=needsAction"
            && p.RecipientUserId == ownerId);

        var offerNotif = notifier.DispatchedPayloads.Single(p => p.RelatedTransportId == m1);
        offerNotif.Title.Should().Contain("2 pending seat requests");
        offerNotif.Body.Should().Contain("Tallinn → Tartu");

        var needNotif = notifier.DispatchedPayloads.Single(p => p.RelatedTransportId == mNeedAd);
        needNotif.Title.Should().Contain("Ootab kinnitust: 1 sõidupakkumine");

        uow.ReminderLogRepo.RecordedLogs.Should().Contain(l =>
            l.TransportId == m1 && l.UserId == ownerId && l.LeadMinutes == DepartureReminderService.PendingMatchTriageLeadMinutes);

        // Second sweep (even if a 3rd pending request arrives for the same offer) must be idempotent
        var m3 = new Guid("00000000-0000-0000-0000-000000000016");
        uow.TransportRepo.PendingCandidates.Add(
            CreatePendingCandidate(m3, offerId, isNeedAd: false, FixedNow.AddHours(4), ownerId));
        uow.ReminderLogRepo.TrackListing(m3, offerId, isNeedAd: false);

        var secondSweep = await service.SendDueRemindersAsync(batchSize: 2, utcNow: FixedNow);
        secondSweep.Should().Be(0);
    }

    [Fact]
    public async Task SendDueRemindersAsync_WhenSubmittedMatchIsAcceptedAfterTriage_StillSendsAcceptedDepartureReminder()
    {
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();
        var offerId = Guid.NewGuid();
        var transportId = Guid.NewGuid();
        var startAt = FixedNow.AddHours(3);

        var uow = new StubUnitOfWork();
        uow.TransportRepo.PendingCandidates.Add(
            CreatePendingCandidate(transportId, offerId, isNeedAd: false, startAt, driverId));
        uow.ReminderLogRepo.TrackListing(transportId, offerId, isNeedAd: false);

        var notifier = new RecordingNotificationService();
        var service = new DepartureReminderService(uow, notifier, NullLogger<DepartureReminderService>.Instance);

        // T-3h: triage reminder sent to listing owner
        (await service.SendDueRemindersAsync(batchSize: 10, utcNow: FixedNow)).Should().Be(1);

        // Match is accepted -> moves from PendingCandidates to accepted Candidates
        uow.TransportRepo.PendingCandidates.Clear();
        uow.TransportRepo.Candidates.Add(CreateCandidate(transportId, startAt, passengerId, driverId));

        // T-45m: accepted 60m departure reminders still dispatch for both participants without colliding with triage sentinel (-1)
        var acceptedSweep = await service.SendDueRemindersAsync(batchSize: 10, utcNow: startAt.AddMinutes(-45));
        acceptedSweep.Should().Be(2);
    }

    [Fact]
    public void NotificationLocalizer_RendersPendingMatchTriageReminderAndPreDepartureExpiredInEnglishAndEstonian()
    {
        var startAt = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var cutoffAt = startAt.AddMinutes(-60);

        var triageTemplate = new NotificationTemplate(
            NotificationContentKey.PendingMatchTriageReminder,
            new Dictionary<string, string>
            {
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu",
                ["startAtUtc"] = startAt.ToString("O", CultureInfo.InvariantCulture),
                ["decisionCutoffAtUtc"] = cutoffAt.ToString("O", CultureInfo.InvariantCulture),
                ["pendingCount"] = "2",
                ["targetAdType"] = "Offer"
            });

        var enTriage = NotificationLocalizer.Render(triageTemplate, "en-GB");
        enTriage.Title.Should().Contain("2 pending seat requests").And.Contain("Tallinn → Tartu");
        enTriage.Body.Should().Contain("Respond by").And.Contain("expire automatically");

        var etTriage = NotificationLocalizer.Render(triageTemplate, "et");
        etTriage.Title.Should().Contain("2 kohasoovi").And.Contain("Tallinn → Tartu");
        etTriage.Body.Should().Contain("Vasta hiljemalt").And.Contain("automaatselt aeguvad");

        var expiredRequestTemplate = new NotificationTemplate(
            NotificationContentKey.RideRequestExpired,
            new Dictionary<string, string>
            {
                ["originCity"] = "Tallinn",
                ["destinationCity"] = "Tartu",
                ["cutoffMinutes"] = "60"
            });

        var enExpired = NotificationLocalizer.Render(expiredRequestTemplate, "en-GB");
        enExpired.Title.Should().Be("Ride request expired: Tallinn → Tartu");
        enExpired.Body.Should().Contain("at least 1 hour before departure");

        var etExpired = NotificationLocalizer.Render(expiredRequestTemplate, "et");
        etExpired.Title.Should().Be("Kohasoov aegus: Tallinn → Tartu");
        etExpired.Body.Should().Contain("vähemalt 1 tund enne väljumist");
    }

    [Fact]
    public async Task SendDueRemindersAsync_DoesNotRecordClaim_WhenTokenCancelledBeforeTryRecordSentAsync()
    {
        var transportId = Guid.NewGuid();
        var passengerId = Guid.NewGuid();
        var driverId = Guid.NewGuid();

        var uow = new StubUnitOfWork();
        uow.TransportRepo.Candidates.Add(
            CreateCandidate(transportId, FixedNow.AddMinutes(45), passengerId, driverId));

        using var cts = new CancellationTokenSource();
        uow.TransportRepo.OnAfterQuery = () => cts.Cancel();

        var notifier = new RecordingNotificationService();
        var service = new DepartureReminderService(uow, notifier, NullLogger<DepartureReminderService>.Instance);

        var act = () => service.SendDueRemindersAsync(batchSize: 10, utcNow: FixedNow, cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        uow.ReminderLogRepo.TryRecordAttempts.Should().Be(0);
        uow.ReminderLogRepo.RecordedLogs.Should().BeEmpty();
        notifier.DispatchedRecipients.Should().BeEmpty();
    }

    private static DueDepartureReminderCandidate CreateCandidate(
        Guid transportId,
        DateTime startAtUtc,
        Guid passengerId,
        Guid driverId) =>
        new(
            transportId,
            Guid.NewGuid(),
            IsNeedAd: false,
            startAtUtc,
            "Tallinn",
            "Tartu",
            passengerId,
            "passenger@rideshare.ee",
            "Liis Lepp",
            "en-GB",
            null,
            PassengerIsActive: true,
            driverId,
            "driver@rideshare.ee",
            "Marten Mägi",
            "en-GB",
            null,
            DriverIsActive: true);

    private static PendingMatchTriageCandidate CreatePendingCandidate(
        Guid transportId,
        Guid targetAdId,
        bool isNeedAd,
        DateTime startAtUtc,
        Guid ownerUserId,
        string? preferredLocale = "en-GB") =>
        new(
            transportId,
            targetAdId,
            isNeedAd,
            startAtUtc,
            "Tallinn",
            "Tartu",
            ownerUserId,
            "owner@rideshare.ee",
            "Marten Mägi",
            preferredLocale,
            OwnerIsActive: true);

    private sealed class RecordingNotificationService : INotificationService
    {
        public List<Guid> DispatchedTransportIds { get; } = [];
        public List<(Guid TransportId, Guid UserId)> DispatchedRecipients { get; } = [];
        public List<NotificationRecipientPayload> DispatchedPayloads { get; } = [];
        public List<CancellationToken> ObservedCancellationTokens { get; } = [];
        public Func<ENotificationType, IReadOnlyList<NotificationRecipientPayload>, CancellationToken, Task>? OnNotifyManyTemplated { get; set; }

        public Task<NotificationsResponse> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, bool unreadOnly = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<NotificationModel>> MarkAsReadAsync(Guid notificationId, Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<MarkAllReadResponse> MarkAllAsReadAsync(Guid actingUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationPreferencesResponse> UpdatePreferencesAsync(Guid userId, UpdateNotificationPreferencesRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task NotifyAsync(Guid recipientUserId, ENotificationType type, string title, string body, string? linkUrl = null, Guid? relatedTransportId = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task NotifyManyAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default)
        {
            ObservedCancellationTokens.Add(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var r in recipients)
            {
                DispatchedPayloads.Add(r);
                if (r.RelatedTransportId.HasValue)
                {
                    DispatchedTransportIds.Add(r.RelatedTransportId.Value);
                    DispatchedRecipients.Add((r.RelatedTransportId.Value, r.RecipientUserId));
                }
            }

            return Task.CompletedTask;
        }

        public async Task NotifyManyTemplatedAsync(ENotificationType type, IReadOnlyList<NotificationRecipientPayload> recipients, CancellationToken cancellationToken = default)
        {
            if (OnNotifyManyTemplated != null)
            {
                ObservedCancellationTokens.Add(cancellationToken);
                await OnNotifyManyTemplated(type, recipients, cancellationToken);
                return;
            }

            await NotifyManyAsync(type, recipients, cancellationToken);
        }
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public StubTransportRepository TransportRepo { get; } = new();
        public StubDepartureReminderLogRepository ReminderLogRepo { get; } = new();
        public int ClearChangeTrackerCalls { get; private set; }

        public bool IgnoreCursor
        {
            get => TransportRepo.IgnoreCursor;
            set => TransportRepo.IgnoreCursor = value;
        }

        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => throw new NotSupportedException();
        public ITransportRepository Transports => TransportRepo;
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => throw new NotSupportedException();
        public IDepartureReminderLogRepository DepartureReminderLogs => ReminderLogRepo;
        public ITripShareRepository TripShares => throw new NotSupportedException();
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => throw new NotSupportedException();
        public IUserBlockRepository UserBlocks => throw new NotSupportedException();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public IUserRepository Users => throw new NotSupportedException();
        public Schedule AddSchedule(Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() => ClearChangeTrackerCalls++;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull => action(cancellationToken);
    }

    private sealed class StubDepartureReminderLogRepository : IDepartureReminderLogRepository
    {
        private readonly Dictionary<Guid, (Guid TransportId, Guid UserId, int LeadMinutes, DateTime ScheduledDepartureAtUtc)> _logsById = [];
        private readonly Dictionary<Guid, (Guid TargetAdId, bool IsNeedAd)> _listingByTransportId = [];
        public List<Guid> DeletedLogIds { get; } = [];
        public int TryRecordAttempts { get; private set; }
        public Action<DepartureReminderLog>? OnClaimRecorded { get; set; }

        public IReadOnlyCollection<(Guid TransportId, Guid UserId, int LeadMinutes, DateTime ScheduledDepartureAtUtc)> RecordedLogs =>
            _logsById.Values;

        public void TrackListing(Guid transportId, Guid targetAdId, bool isNeedAd)
        {
            _listingByTransportId[transportId] = (targetAdId, isNeedAd);
        }

        public void SeedSent(Guid transportId, Guid userId, int leadMinutes, DateTime scheduledDepartureAtUtc)
        {
            _logsById[Guid.NewGuid()] = (transportId, userId, leadMinutes, DateTime.SpecifyKind(scheduledDepartureAtUtc, DateTimeKind.Utc));
        }

        public Task<HashSet<(Guid TransportId, Guid UserId, int LeadMinutes, DateTime ScheduledDepartureAtUtc)>> GetSentKeysAsync(
            IReadOnlyCollection<Guid> transportIds,
            CancellationToken cancellationToken = default)
        {
            var idSet = transportIds.ToHashSet();
            return Task.FromResult(_logsById.Values.Where(k => idSet.Contains(k.TransportId)).ToHashSet());
        }

        public Task<HashSet<(Guid TargetAdId, bool IsNeedAd, Guid UserId, DateTime ScheduledDepartureAtUtc)>> GetSentTriageListingKeysAsync(
            IReadOnlyCollection<Guid> needIds,
            IReadOnlyCollection<Guid> offerIds,
            int triageLeadMinutes,
            CancellationToken cancellationToken = default)
        {
            var needSet = needIds.ToHashSet();
            var offerSet = offerIds.ToHashSet();
            var result = new HashSet<(Guid TargetAdId, bool IsNeedAd, Guid UserId, DateTime ScheduledDepartureAtUtc)>();

            foreach (var entry in _logsById.Values.Where(v => v.LeadMinutes == triageLeadMinutes))
            {
                if (_listingByTransportId.TryGetValue(entry.TransportId, out var listing)
                    && (listing.IsNeedAd ? needSet.Contains(listing.TargetAdId) : offerSet.Contains(listing.TargetAdId)))
                {
                    result.Add((listing.TargetAdId, listing.IsNeedAd, entry.UserId, entry.ScheduledDepartureAtUtc));
                }
            }

            return Task.FromResult(result);
        }

        public Task<bool> TryRecordSentAsync(DepartureReminderLog log, CancellationToken cancellationToken = default)
        {
            TryRecordAttempts++;
            cancellationToken.ThrowIfCancellationRequested();

            var key = (log.TransportId, log.UserId, log.LeadMinutes, DateTime.SpecifyKind(log.ScheduledDepartureAtUtc, DateTimeKind.Utc));
            if (_logsById.Values.Contains(key))
            {
                return Task.FromResult(false);
            }

            _logsById[log.Id] = key;
            OnClaimRecorded?.Invoke(log);
            return Task.FromResult(true);
        }

        public Task DeleteByIdAsync(Guid logId, CancellationToken cancellationToken = default)
        {
            DeletedLogIds.Add(logId);
            _logsById.Remove(logId);
            return Task.CompletedTask;
        }
    }

    private sealed class StubTransportRepository : ITransportRepository
    {
        public List<DueDepartureReminderCandidate> Candidates { get; } = [];
        public List<PendingMatchTriageCandidate> PendingCandidates { get; } = [];
        public List<(DateTime? AfterStartAtUtc, Guid? AfterTransportId)> QueryCursors { get; } = [];
        public bool IgnoreCursor { get; set; }
        public Action? OnAfterQuery { get; set; }

        public Task<IReadOnlyList<PendingMatchTriageCandidate>> GetPendingMatchesForTriageRemindersAsync(
            DateTime minStartAtUtc,
            DateTime maxStartAtUtc,
            int batchSize,
            DateTime? afterStartAtUtc = null,
            Guid? afterTransportId = null,
            CancellationToken cancellationToken = default)
        {
            IEnumerable<PendingMatchTriageCandidate> query = PendingCandidates
                .Where(c => c.StartAtUtc > minStartAtUtc && c.StartAtUtc <= maxStartAtUtc);

            if (!IgnoreCursor && afterStartAtUtc.HasValue)
            {
                query = afterTransportId.HasValue
                    ? query.Where(c => c.StartAtUtc > afterStartAtUtc.Value
                                       || (c.StartAtUtc == afterStartAtUtc.Value && c.TransportId.CompareTo(afterTransportId.Value) > 0))
                    : query.Where(c => c.StartAtUtc > afterStartAtUtc.Value);
            }

            IReadOnlyList<PendingMatchTriageCandidate> result = query
                .OrderBy(c => c.StartAtUtc)
                .ThenBy(c => c.TransportId)
                .Take(batchSize)
                .ToList();

            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(
            DateTime minStartAtUtc,
            DateTime maxStartAtUtc,
            int batchSize,
            DateTime? afterStartAtUtc = null,
            Guid? afterTransportId = null,
            CancellationToken cancellationToken = default)
        {
            QueryCursors.Add((afterStartAtUtc, afterTransportId));

            IEnumerable<DueDepartureReminderCandidate> query = Candidates
                .Where(c => c.StartAtUtc > minStartAtUtc && c.StartAtUtc <= maxStartAtUtc);

            if (!IgnoreCursor && afterStartAtUtc.HasValue)
            {
                query = afterTransportId.HasValue
                    ? query.Where(c => c.StartAtUtc > afterStartAtUtc.Value
                                       || (c.StartAtUtc == afterStartAtUtc.Value && c.TransportId.CompareTo(afterTransportId.Value) > 0))
                    : query.Where(c => c.StartAtUtc > afterStartAtUtc.Value);
            }

            IReadOnlyList<DueDepartureReminderCandidate> result = query
                .OrderBy(c => c.StartAtUtc)
                .ThenBy(c => c.TransportId)
                .Take(batchSize)
                .ToList();

            OnAfterQuery?.Invoke();
            return Task.FromResult(result);
        }

        public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(Guid needId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(Guid offerId, Guid? onlySubmitterUserId, Guid viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, ETransportStatus? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(Guid userId, int page, int pageSize, bool includePast = false, ScheduleTimeframeFilter? timeframe = null, ScheduleStatusFilter? status = null, bool needsReview = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetCompletedRidesCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(DateTime cutoffUtc, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsCompletedAsync(Guid transportId, DateTime completedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsCompletedAsync(Guid transportId, DateTime completedAtUtc, DateTime? reviewRemindersClaimedUntilUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryClaimReviewRemindersAsync(Guid transportId, DateTime utcNow, DateTime leaseUntilUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReleaseReviewRemindersClaimAsync(Guid transportId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task MarkReviewRemindersProcessedAsync(Guid transportId, DateTime processedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(DateTime utcNow, int batchSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryMarkAsExpiredAsync(Guid transportId, DateTime expiredAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TryReportNoShowAsync(Transport transport, ETransportStatus expectedStatus, Guid reportedByUserId, DateTime reportedAtUtc, string? reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ConversationsResponse> GetConversationsPagedAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(Guid offerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> GetNoShowCountForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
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
        public Transport Add(Transport transport) => throw new NotSupportedException();
    }
}