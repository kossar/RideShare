using System.Globalization;
using Microsoft.Extensions.Logging;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class SavedAlertService : ISavedAlertService
{
    public const int MaxAlertsPerUser = 50;

    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly ILogger<SavedAlertService> _logger;

    public SavedAlertService(
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        ILogger<SavedAlertService> logger)
    {
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _logger = logger;
    }

    public Task<PagedResult<SavedAlertModel>> GetAllByUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.SavedAlerts.GetPagedByUserAsync(userId, normalizedPage, normalizedPageSize, cancellationToken);
    }

    public Task<SavedAlertModel?> GetByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return _unitOfWork.SavedAlerts.GetDtoByIdAsync(id, userId, cancellationToken);
    }

    public async Task<ServiceResult<SavedAlertModel>> CreateAsync(
        CreateSavedAlertRequest request,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var existingCount = await _unitOfWork.SavedAlerts.CountActiveByUserAsync(userId, cancellationToken);
        if (existingCount >= MaxAlertsPerUser)
        {
            return ServiceResult.BadRequest<SavedAlertModel>(
                $"You can have at most {MaxAlertsPerUser} saved alerts.");
        }

        var adType = ParseAdType(request.AdType);
        var originCity = NormalizeCity(request.OriginCity);
        var destinationCity = NormalizeCity(request.DestinationCity);

        var entity = new SavedAlert
        {
            UserId = userId,
            AdType = adType,
            OriginCity = originCity,
            DestinationCity = destinationCity,
            FromDate = request.FromDate.HasValue ? AdFilterParams.ToUtc(request.FromDate.Value) : null,
            ToDate = request.ToDate.HasValue ? AdFilterParams.ToUtc(request.ToDate.Value) : null,
            MaxPrice = request.MaxPrice,
            MinSeats = request.MinSeats,
            IsActive = true
        };

        _unitOfWork.SavedAlerts.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult.Ok(ToModel(entity));
    }

    public async Task<bool> DeleteAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.SavedAlerts.GetByIdForDeleteAsync(id, userId, cancellationToken);
        if (existing == null)
        {
            return false;
        }

        _unitOfWork.SavedAlerts.Remove(existing);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task NotifyMatchingAlertsAsync(
        AlertMatchContext context,
        CancellationToken cancellationToken = default)
    {
        if (context.AdType == EAlertAdType.Any || context.Occurrences.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var futureOccurrences = context.Occurrences
            .Where(o => o.StartAtUtc > now)
            .OrderBy(o => o.StartAtUtc)
            .ToList();
        if (futureOccurrences.Count == 0)
        {
            return;
        }

        var originCity = context.OriginCity.Trim();
        var destinationCity = context.DestinationCity.Trim();
        var minStart = futureOccurrences[0].StartAtUtc;
        var maxStart = futureOccurrences[^1].StartAtUtc;

        var candidates = await _unitOfWork.SavedAlerts.GetMatchingCandidatesAsync(
            context.AdType,
            context.PosterUserId,
            originCity,
            destinationCity,
            context.Price,
            context.SeatOrPersonCount,
            minStart,
            maxStart,
            cancellationToken);

        if (candidates.Count == 0)
        {
            return;
        }

        var matchedByUser = new Dictionary<Guid, (SavedAlertMatchCandidate Candidate, AlertMatchOccurrence Occurrence)>();
        foreach (var candidate in candidates)
        {
            if (matchedByUser.ContainsKey(candidate.UserId))
            {
                continue;
            }

            if (!MatchesCity(originCity, candidate.OriginCity)
                || !MatchesCity(destinationCity, candidate.DestinationCity))
            {
                continue;
            }

            var matchingOccurrence = futureOccurrences.FirstOrDefault(o =>
                MatchesDateRange(o.StartAtUtc, candidate.FromDate, candidate.ToDate));
            if (matchingOccurrence == null)
            {
                continue;
            }

            matchedByUser[candidate.UserId] = (candidate, matchingOccurrence);
        }

        if (matchedByUser.Count == 0)
        {
            return;
        }

        var adLabel = context.AdType == EAlertAdType.Offer ? "ride offer" : "ride request";
        var routePrefix = context.AdType == EAlertAdType.Offer ? "/transportoffers" : "/transportneeds";
        var unitLabel = context.AdType == EAlertAdType.Offer ? "seats" : "passengers";
        var routeLabel = $"{originCity} → {destinationCity}";
        var title = context.AdType == EAlertAdType.Offer
            ? $"New ride offer: {routeLabel}"
            : $"New ride request: {routeLabel}";

        var notifications = new List<NotificationRecipientPayload>(matchedByUser.Count);
        foreach (var (_, (candidate, occurrence)) in matchedByUser)
        {
            var body = string.Create(
                CultureInfo.InvariantCulture,
                $"A new {adLabel} from {originCity} to {destinationCity} on {occurrence.StartAtUtc:yyyy-MM-dd HH:mm} UTC (€{context.Price:0.##}, {context.SeatOrPersonCount} {unitLabel}) matched your saved alert.");

            notifications.Add(new NotificationRecipientPayload(
                candidate.UserId,
                candidate.Email,
                candidate.FullName,
                title,
                body,
                $"{routePrefix}/{occurrence.AdId}"));
        }

        await _notificationService.NotifyManyAsync(
            ENotificationType.AlertMatched,
            notifications,
            cancellationToken);

        _logger.LogInformation(
            "Notified {SubscriberCount} user(s) for matching {AdType} alert on route {Origin} -> {Destination}.",
            notifications.Count,
            context.AdType,
            originCity,
            destinationCity);
    }

    public static bool MatchesCity(string adCity, string? alertCity)
    {
        if (string.IsNullOrWhiteSpace(alertCity))
        {
            return true;
        }

        return adCity.Contains(alertCity.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static bool MatchesDateRange(DateTime startAtUtc, DateTime? fromDateUtc, DateTime? toDateUtc)
    {
        if (fromDateUtc.HasValue && startAtUtc < AdFilterParams.ToUtc(fromDateUtc.Value))
        {
            return false;
        }

        if (toDateUtc.HasValue)
        {
            var toUtc = AdFilterParams.ToUtc(toDateUtc.Value);
            if (toUtc.TimeOfDay == TimeSpan.Zero && toUtc.Date < DateTime.MaxValue.Date)
            {
                if (startAtUtc >= toUtc.AddDays(1))
                {
                    return false;
                }
            }
            else if (startAtUtc > toUtc)
            {
                return false;
            }
        }

        return true;
    }

    private static EAlertAdType ParseAdType(string? raw)
    {
        if (string.Equals(raw?.Trim(), "Need", StringComparison.OrdinalIgnoreCase))
        {
            return EAlertAdType.Need;
        }

        if (string.Equals(raw?.Trim(), "Any", StringComparison.OrdinalIgnoreCase))
        {
            return EAlertAdType.Any;
        }

        return EAlertAdType.Offer;
    }

    private static string? NormalizeCity(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();

    private static SavedAlertModel ToModel(SavedAlert entity) => new()
    {
        Id = entity.Id,
        AdType = entity.AdType.ToString(),
        OriginCity = entity.OriginCity,
        DestinationCity = entity.DestinationCity,
        FromDate = entity.FromDate,
        ToDate = entity.ToDate,
        MaxPrice = entity.MaxPrice,
        MinSeats = entity.MinSeats,
        IsActive = entity.IsActive,
        CreatedAt = entity.CreatedAt
    };
}