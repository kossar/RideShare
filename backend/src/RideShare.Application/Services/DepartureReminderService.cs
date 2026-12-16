using System.Globalization;
using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

/// <summary>
/// Dispatches idempotent pre-departure reminders for accepted upcoming rides
/// according to each participant's configured lead times.
/// </summary>
public class DepartureReminderService : IDepartureReminderService
{
    public const int PendingMatchTriageLeadMinutes = -1;
    private const int DefaultBatchSize = 100;
    private const int MaxBatchSize = 500;
    private const int MaxBatchesPerSweep = 100;

    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly ILogger<DepartureReminderService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly PendingMatchTimingOptions _pendingMatchTimingOptions;

    public DepartureReminderService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        ILogger<DepartureReminderService> logger,
        TimeProvider? timeProvider = null,
        PendingMatchTimingOptions? pendingMatchTimingOptions = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _pendingMatchTimingOptions = pendingMatchTimingOptions ?? new PendingMatchTimingOptions();
    }

    public async Task<int> SendDueRemindersAsync(
        int batchSize = DefaultBatchSize,
        DateTime? utcNow = null,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = utcNow.HasValue
            ? DateTime.SpecifyKind(utcNow.Value, DateTimeKind.Utc)
            : _timeProvider.GetUtcNow().UtcDateTime;
        var effectiveBatchSize = batchSize <= 0 ? DefaultBatchSize : Math.Min(batchSize, MaxBatchSize);
        var maxStartAtUtc = nowUtc.AddMinutes(DepartureReminderSchedule.MaxLeadMinutes);

        DateTime? afterStartAtUtc = null;
        Guid? afterTransportId = null;
        var seenTransportIds = new HashSet<Guid>();
        var sentCount = 0;

        for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidates = await _unitOfWork.Transports.GetAcceptedRidesForDepartureRemindersAsync(
                nowUtc,
                maxStartAtUtc,
                effectiveBatchSize,
                afterStartAtUtc,
                afterTransportId,
                cancellationToken);

            if (candidates.Count == 0)
            {
                break;
            }

            var sentKeys = await _unitOfWork.DepartureReminderLogs.GetSentKeysAsync(
                candidates.Select(c => c.TransportId).Distinct().ToArray(),
                cancellationToken);

            foreach (var ride in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!seenTransportIds.Add(ride.TransportId))
                {
                    continue;
                }

                sentCount += await ProcessRideAsync(ride, nowUtc, sentKeys, cancellationToken);
            }

            if (candidates.Count < effectiveBatchSize)
            {
                break;
            }

            var lastCandidate = candidates[^1];
            var nextStartAtUtc = DateTime.SpecifyKind(lastCandidate.StartAtUtc, DateTimeKind.Utc);
            if (afterStartAtUtc == nextStartAtUtc && afterTransportId == lastCandidate.TransportId)
            {
                break;
            }

            afterStartAtUtc = nextStartAtUtc;
            afterTransportId = lastCandidate.TransportId;
        }

        sentCount += await SendPendingMatchTriageRemindersAsync(effectiveBatchSize, nowUtc, cancellationToken);

        return sentCount;
    }

    private async Task<int> SendPendingMatchTriageRemindersAsync(
        int effectiveBatchSize,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var decisionCutoff = _pendingMatchTimingOptions.ResolveDecisionCutoff();
        var triageWindow = _pendingMatchTimingOptions.ResolveTriageReminderWindow();
        if (triageWindow <= decisionCutoff)
        {
            return 0;
        }

        var minStartAtUtc = nowUtc + decisionCutoff;
        var maxStartAtUtc = nowUtc + triageWindow;

        DateTime? afterStartAtUtc = null;
        Guid? afterTransportId = null;
        var seenTransportIds = new HashSet<Guid>();
        var dispatchedListings = new HashSet<(Guid TargetAdId, bool IsNeedAd, Guid UserId, DateTime ScheduledDepartureAtUtc)>();
        var sentCount = 0;

        for (var batchIndex = 0; batchIndex < MaxBatchesPerSweep; batchIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidates = await _unitOfWork.Transports.GetPendingMatchesForTriageRemindersAsync(
                minStartAtUtc,
                maxStartAtUtc,
                effectiveBatchSize,
                afterStartAtUtc,
                afterTransportId,
                cancellationToken);

            if (candidates.Count == 0)
            {
                break;
            }

            var unseenCandidates = new List<PendingMatchTriageCandidate>(candidates.Count);
            foreach (var candidate in candidates)
            {
                if (seenTransportIds.Add(candidate.TransportId))
                {
                    unseenCandidates.Add(candidate);
                }
            }

            if (unseenCandidates.Count > 0)
            {
                var needIds = unseenCandidates.Where(c => c.IsNeedAd).Select(c => c.TargetAdId).Distinct().ToArray();
                var offerIds = unseenCandidates.Where(c => !c.IsNeedAd).Select(c => c.TargetAdId).Distinct().ToArray();

                var sentListingKeys = await _unitOfWork.DepartureReminderLogs.GetSentTriageListingKeysAsync(
                    needIds,
                    offerIds,
                    PendingMatchTriageLeadMinutes,
                    cancellationToken);

                foreach (var group in unseenCandidates.GroupBy(c => (
                    c.TargetAdId,
                    c.IsNeedAd,
                    OwnerUserId: c.OwnerUserId,
                    ScheduledUtc: DateTime.SpecifyKind(c.StartAtUtc, DateTimeKind.Utc))))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var representative = group.OrderBy(c => c.TransportId).First();
                    if (!representative.OwnerIsActive)
                    {
                        continue;
                    }

                    if (sentListingKeys.Contains(group.Key) || dispatchedListings.Contains(group.Key))
                    {
                        continue;
                    }

                    var log = new DepartureReminderLog
                    {
                        Id = Guid.NewGuid(),
                        TransportId = representative.TransportId,
                        UserId = representative.OwnerUserId,
                        LeadMinutes = PendingMatchTriageLeadMinutes,
                        ScheduledDepartureAtUtc = group.Key.ScheduledUtc,
                        SentAtUtc = nowUtc
                    };

                    var template = BuildPendingMatchTriageTemplate(
                        representative,
                        group.Count(),
                        group.Key.ScheduledUtc,
                        group.Key.ScheduledUtc - decisionCutoff);

                    var dispatched = await ClaimAndDispatchReminderAsync(
                        log,
                        representative.OwnerUserId,
                        representative.OwnerEmail,
                        representative.OwnerFullName,
                        representative.OwnerPreferredLocale,
                        "/my-schedule?tab=needsAction",
                        representative.TransportId,
                        template,
                        "pending match triage",
                        cancellationToken);

                    if (dispatched)
                    {
                        sentListingKeys.Add(group.Key);
                        dispatchedListings.Add(group.Key);
                        sentCount++;
                    }
                    else
                    {
                        sentListingKeys.Add(group.Key);
                    }
                }
            }

            if (candidates.Count < effectiveBatchSize)
            {
                break;
            }

            var lastCandidate = candidates[^1];
            var nextStartAtUtc = DateTime.SpecifyKind(lastCandidate.StartAtUtc, DateTimeKind.Utc);
            if (afterStartAtUtc == nextStartAtUtc && afterTransportId == lastCandidate.TransportId)
            {
                break;
            }

            afterStartAtUtc = nextStartAtUtc;
            afterTransportId = lastCandidate.TransportId;
        }

        return sentCount;
    }

    private async Task<int> ProcessRideAsync(
        DueDepartureReminderCandidate ride,
        DateTime nowUtc,
        HashSet<(Guid TransportId, Guid UserId, int LeadMinutes, DateTime ScheduledDepartureAtUtc)> sentKeys,
        CancellationToken cancellationToken)
    {
        var dispatched = 0;
        var scheduledUtc = DateTime.SpecifyKind(ride.StartAtUtc, DateTimeKind.Utc);
        var linkUrl = ride.IsNeedAd
            ? $"/transportneeds/{ride.TargetAdId}"
            : $"/transportoffers/{ride.TargetAdId}";

        if (ride.PassengerIsActive && ride.PassengerUserId != ride.DriverUserId)
        {
            dispatched += await ProcessParticipantAsync(
                ride,
                ride.PassengerUserId,
                ride.PassengerEmail,
                ride.PassengerFullName,
                ride.PassengerPreferredLocale,
                ride.PassengerDepartureReminderMinutes,
                ride.DriverFullName,
                "passenger",
                linkUrl,
                scheduledUtc,
                nowUtc,
                sentKeys,
                cancellationToken);
        }

        if (ride.DriverIsActive)
        {
            dispatched += await ProcessParticipantAsync(
                ride,
                ride.DriverUserId,
                ride.DriverEmail,
                ride.DriverFullName,
                ride.DriverPreferredLocale,
                ride.DriverDepartureReminderMinutes,
                ride.PassengerFullName,
                "driver",
                linkUrl,
                scheduledUtc,
                nowUtc,
                sentKeys,
                cancellationToken);
        }

        return dispatched;
    }

    private async Task<int> ProcessParticipantAsync(
        DueDepartureReminderCandidate ride,
        Guid userId,
        string? email,
        string fullName,
        string? preferredLocale,
        string? configuredMinutesRaw,
        string counterpartName,
        string role,
        string linkUrl,
        DateTime scheduledUtc,
        DateTime nowUtc,
        HashSet<(Guid TransportId, Guid UserId, int LeadMinutes, DateTime ScheduledDepartureAtUtc)> sentKeys,
        CancellationToken cancellationToken)
    {
        var configured = DepartureReminderSchedule.Parse(configuredMinutesRaw);
        var dueLeadTimes = DepartureReminderSchedule.GetDueLeadMinutes(configured, scheduledUtc, nowUtc);
        if (dueLeadTimes.Count == 0)
        {
            return 0;
        }

        var dispatched = 0;
        foreach (var leadMinutes in dueLeadTimes)
        {
            var key = (ride.TransportId, userId, leadMinutes, scheduledUtc);
            if (sentKeys.Contains(key))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();

            var log = new DepartureReminderLog
            {
                Id = Guid.NewGuid(),
                TransportId = ride.TransportId,
                UserId = userId,
                LeadMinutes = leadMinutes,
                ScheduledDepartureAtUtc = scheduledUtc,
                SentAtUtc = nowUtc
            };

            var effectiveLinkUrl = leadMinutes == 1440 ? "/my-schedule" : linkUrl;
            var template = BuildTemplate(ride, leadMinutes, scheduledUtc, counterpartName, role);
            if (await ClaimAndDispatchReminderAsync(
                    log,
                    userId,
                    email,
                    fullName,
                    preferredLocale,
                    effectiveLinkUrl,
                    ride.TransportId,
                    template,
                    $"lead {leadMinutes}m",
                    cancellationToken))
            {
                sentKeys.Add(key);
                dispatched++;
            }
            else
            {
                sentKeys.Add(key);
            }
        }

        return dispatched;
    }

    private async Task<bool> ClaimAndDispatchReminderAsync(
        DepartureReminderLog log,
        Guid userId,
        string? email,
        string fullName,
        string? preferredLocale,
        string linkUrl,
        Guid relatedTransportId,
        NotificationTemplate template,
        string contextLabel,
        CancellationToken cancellationToken)
    {
        bool claimed;
        try
        {
            claimed = await _unitOfWork.DepartureReminderLogs.TryRecordSentAsync(log, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _unitOfWork.ClearChangeTracker();
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            _logger.LogWarning(
                ex,
                "Failed to record departure reminder claim ({Context}) for transport {TransportId}, user {UserId}.",
                contextLabel,
                relatedTransportId,
                userId);
            return false;
        }

        if (!claimed)
        {
            return false;
        }

        try
        {
            var rendered = NotificationLocalizer.Render(template, preferredLocale);

            await _notificationService.NotifyManyTemplatedAsync(
                ENotificationType.DepartureReminder,
                [
                    new NotificationRecipientPayload(
                        userId,
                        email,
                        fullName,
                        rendered.Title,
                        rendered.Body,
                        linkUrl,
                        relatedTransportId,
                        template,
                        preferredLocale)
                ],
                CancellationToken.None);

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _unitOfWork.ClearChangeTracker();
            await TryReleaseClaimSafelyAsync(log.Id);
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            await TryReleaseClaimSafelyAsync(log.Id);
            _logger.LogWarning(
                ex,
                "Failed to send departure reminder ({Context}) for transport {TransportId}, user {UserId}.",
                contextLabel,
                relatedTransportId,
                userId);
            return false;
        }
    }

    private async Task TryReleaseClaimSafelyAsync(Guid logId)
    {
        try
        {
            await _unitOfWork.DepartureReminderLogs.DeleteByIdAsync(logId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            _logger.LogWarning(ex, "Failed to release departure reminder claim {LogId}.", logId);
        }
    }

    private static NotificationTemplate BuildTemplate(
        DueDepartureReminderCandidate ride,
        int leadMinutes,
        DateTime scheduledUtc,
        string counterpartName,
        string role)
    {
        var parameters = new Dictionary<string, string>
        {
            ["leadMinutes"] = leadMinutes.ToString(CultureInfo.InvariantCulture),
            ["startAtUtc"] = scheduledUtc.ToString("O", CultureInfo.InvariantCulture),
            ["role"] = role
        };

        if (!string.IsNullOrWhiteSpace(ride.OriginCity))
        {
            parameters["originCity"] = ride.OriginCity.Trim();
        }

        if (!string.IsNullOrWhiteSpace(ride.DestinationCity))
        {
            parameters["destinationCity"] = ride.DestinationCity.Trim();
        }

        if (!string.IsNullOrWhiteSpace(counterpartName))
        {
            parameters["counterpartName"] = counterpartName.Trim();
        }

        return new NotificationTemplate(NotificationContentKey.DepartureReminder, parameters);
    }

    private static NotificationTemplate BuildPendingMatchTriageTemplate(
        PendingMatchTriageCandidate candidate,
        int pendingCount,
        DateTime scheduledUtc,
        DateTime decisionCutoffAtUtc)
    {
        var parameters = new Dictionary<string, string>
        {
            ["pendingCount"] = pendingCount.ToString(CultureInfo.InvariantCulture),
            ["targetAdType"] = candidate.IsNeedAd ? "Need" : "Offer",
            ["startAtUtc"] = scheduledUtc.ToString("O", CultureInfo.InvariantCulture),
            ["decisionCutoffAtUtc"] = DateTime.SpecifyKind(decisionCutoffAtUtc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(candidate.OriginCity))
        {
            parameters["originCity"] = candidate.OriginCity.Trim();
        }

        if (!string.IsNullOrWhiteSpace(candidate.DestinationCity))
        {
            parameters["destinationCity"] = candidate.DestinationCity.Trim();
        }

        return new NotificationTemplate(NotificationContentKey.PendingMatchTriageReminder, parameters);
    }
}