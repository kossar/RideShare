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
    private const int DefaultBatchSize = 100;
    private const int MaxBatchSize = 500;
    private const int MaxBatchesPerSweep = 100;

    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly ILogger<DepartureReminderService> _logger;
    private readonly TimeProvider _timeProvider;

    public DepartureReminderService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        ILogger<DepartureReminderService> logger,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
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
                    "Failed to record departure reminder claim for transport {TransportId}, user {UserId}, lead {LeadMinutes}m.",
                    ride.TransportId,
                    userId,
                    leadMinutes);
                continue;
            }

            if (!claimed)
            {
                sentKeys.Add(key);
                continue;
            }

            try
            {
                var template = BuildTemplate(ride, leadMinutes, scheduledUtc, counterpartName, role);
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
                            ride.TransportId,
                            template,
                            preferredLocale)
                    ],
                    CancellationToken.None);

                sentKeys.Add(key);
                dispatched++;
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
                    "Failed to send departure reminder for transport {TransportId}, user {UserId}, lead {LeadMinutes}m.",
                    ride.TransportId,
                    userId,
                    leadMinutes);
            }
        }

        return dispatched;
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
}