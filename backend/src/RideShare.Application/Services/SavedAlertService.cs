using System.Globalization;
using Microsoft.Extensions.Logging;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;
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

    public async Task<PagedResult<SavedAlertModel>> GetAllByUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var snapshots = await _unitOfWork.SavedAlerts.GetPagedSnapshotsByUserAsync(
            userId,
            normalizedPage,
            normalizedPageSize,
            cancellationToken);

        if (snapshots.Items.Count == 0)
        {
            return new PagedResult<SavedAlertModel>
            {
                Items = [],
                Page = snapshots.Page,
                PageSize = snapshots.PageSize,
                TotalCount = snapshots.TotalCount
            };
        }

        var offerAlertIds = new List<Guid>(snapshots.Items.Count);
        var needAlertIds = new List<Guid>(snapshots.Items.Count);
        foreach (var snapshot in snapshots.Items)
        {
            var adType = ParseAdType(snapshot.Model.AdType);
            if (adType is EAlertAdType.Offer or EAlertAdType.Any)
            {
                offerAlertIds.Add(snapshot.Model.Id);
            }

            if (adType is EAlertAdType.Need or EAlertAdType.Any)
            {
                needAlertIds.Add(snapshot.Model.Id);
            }
        }

        var offerCounts = offerAlertIds.Count > 0
            ? await _unitOfWork.TransportOffers.CountActiveAdsByAlertIdsAsync(userId, offerAlertIds, cancellationToken)
            : null;
        var needCounts = needAlertIds.Count > 0
            ? await _unitOfWork.TransportNeeds.CountActiveAdsByAlertIdsAsync(userId, needAlertIds, cancellationToken)
            : null;

        var items = new List<SavedAlertModel>(snapshots.Items.Count);
        foreach (var snapshot in snapshots.Items)
        {
            var model = snapshot.Model;
            var count = 0;
            if (offerCounts != null && offerCounts.TryGetValue(model.Id, out var offerCount))
            {
                count += offerCount;
            }

            if (needCounts != null && needCounts.TryGetValue(model.Id, out var needCount))
            {
                count += needCount;
            }

            model.MatchingActiveCount = count;
            items.Add(model);
        }

        return new PagedResult<SavedAlertModel>
        {
            Items = items,
            Page = snapshots.Page,
            PageSize = snapshots.PageSize,
            TotalCount = snapshots.TotalCount
        };
    }

    public async Task<ServiceResult<SavedAlertModel>> GetByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _unitOfWork.SavedAlerts.GetSnapshotByIdAsync(id, userId, cancellationToken);
        if (snapshot == null)
        {
            return ServiceResult.NotFound<SavedAlertModel>("Saved alert not found.");
        }

        var model = snapshot.Model;
        model.MatchingActiveCount = await CountMatchingAdsAsync(model, snapshot.IsToDateWholeDay, userId, cancellationToken);
        return ServiceResult.Ok(model);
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

        var entity = new SavedAlert
        {
            UserId = userId,
            IsActive = true
        };
        ApplyRequestToEntity(entity, request);

        _unitOfWork.SavedAlerts.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var model = ToModel(entity);
        model.MatchingActiveCount = await CountMatchingAdsAsync(model, entity.IsToDateWholeDay, userId, cancellationToken);
        return ServiceResult.Ok(model);
    }

    public async Task<ServiceResult<SavedAlertModel>> UpdateAsync(
        Guid id,
        UpdateSavedAlertRequest request,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.SavedAlerts.GetByIdForUpdateAsync(id, userId, cancellationToken);
        if (existing == null)
        {
            return ServiceResult.NotFound<SavedAlertModel>("Saved alert not found.");
        }

        ApplyRequestToEntity(existing, request);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var model = ToModel(existing);
        model.MatchingActiveCount = await CountMatchingAdsAsync(model, existing.IsToDateWholeDay, userId, cancellationToken);
        return ServiceResult.Ok(model);
    }

    public async Task<ServiceResult<SavedAlertModel>> SetActiveAsync(
        Guid id,
        bool isActive,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.SavedAlerts.GetByIdForUpdateAsync(id, userId, cancellationToken);
        if (existing == null)
        {
            return ServiceResult.NotFound<SavedAlertModel>("Saved alert not found.");
        }

        if (!existing.IsActive && isActive)
        {
            var existingCount = await _unitOfWork.SavedAlerts.CountActiveByUserAsync(userId, cancellationToken);
            if (existingCount >= MaxAlertsPerUser)
            {
                return ServiceResult.BadRequest<SavedAlertModel>(
                    $"You can have at most {MaxAlertsPerUser} saved alerts.");
            }
        }

        existing.IsActive = isActive;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var model = ToModel(existing);
        model.MatchingActiveCount = await CountMatchingAdsAsync(model, existing.IsToDateWholeDay, userId, cancellationToken);
        return ServiceResult.Ok(model);
    }

    public async Task<ServiceResult<PagedResult<TransportAdListModel>>> GetMatchesAsync(
        Guid id,
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var snapshot = await _unitOfWork.SavedAlerts.GetSnapshotByIdAsync(id, userId, cancellationToken);
        if (snapshot == null)
        {
            return ServiceResult.NotFound<PagedResult<TransportAdListModel>>("Saved alert not found.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var adType = ParseAdType(snapshot.Model.AdType);
        var filter = ToAdFilterParams(snapshot.Model, snapshot.IsToDateWholeDay);

        if (adType == EAlertAdType.Offer)
        {
            var offers = await _unitOfWork.TransportOffers.GetPagedActiveAdsAsync(
                filterUserId: null,
                viewerUserId: userId,
                normalizedPage,
                normalizedPageSize,
                filter,
                excludeUserId: userId,
                cancellationToken);
            return ServiceResult.Ok(offers);
        }

        if (adType == EAlertAdType.Need)
        {
            var needs = await _unitOfWork.TransportNeeds.GetPagedActiveAdsAsync(
                filterUserId: null,
                viewerUserId: userId,
                normalizedPage,
                normalizedPageSize,
                filter,
                excludeUserId: userId,
                maxPersonCount: null,
                cancellationToken);
            return ServiceResult.Ok(needs);
        }

        var offerCount = await _unitOfWork.TransportOffers.CountActiveAdsAsync(
            filterUserId: null,
            viewerUserId: userId,
            filter,
            excludeUserId: userId,
            cancellationToken);
        var needCount = await _unitOfWork.TransportNeeds.CountActiveAdsAsync(
            filterUserId: null,
            viewerUserId: userId,
            filter,
            excludeUserId: userId,
            maxPersonCount: null,
            cancellationToken);

        var totalCount = offerCount + needCount;
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);
        if (totalCount == 0 || skip >= totalCount)
        {
            return ServiceResult.Ok(PaginationParams.EmptyResult<TransportAdListModel>(normalizedPage, normalizedPageSize, totalCount));
        }

        var neededCount = skip + normalizedPageSize;
        var offerItems = offerCount > 0
            ? await FetchLeadingAdsAsync(
                (p, ps, ct) => _unitOfWork.TransportOffers.GetPagedActiveAdsAsync(null, userId, p, ps, filter, excludeUserId: userId, ct),
                Math.Min(offerCount, neededCount),
                cancellationToken)
            : [];
        var needItems = needCount > 0
            ? await FetchLeadingAdsAsync(
                (p, ps, ct) => _unitOfWork.TransportNeeds.GetPagedActiveAdsAsync(null, userId, p, ps, filter, excludeUserId: userId, maxPersonCount: null, ct),
                Math.Min(needCount, neededCount),
                cancellationToken)
            : [];

        var merged = offerItems
            .Concat(needItems)
            .OrderBy(a => a.StartAt)
            .ThenByDescending(a => a.CreatedAt)
            .Skip(skip)
            .Take(normalizedPageSize)
            .ToList();

        return ServiceResult.Ok(new PagedResult<TransportAdListModel>
        {
            Items = merged,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        });
    }

    public async Task<ServiceResult> DeleteAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.SavedAlerts.GetByIdForDeleteAsync(id, userId, cancellationToken);
        if (existing == null)
        {
            return ServiceResult.NotFound("Saved alert not found.");
        }

        _unitOfWork.SavedAlerts.Remove(existing);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return ServiceResult.Ok();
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
            context.LuggageSize,
            context.PetsAllowed,
            context.SmokingAllowed,
            context.FlexiblePickup,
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

            if (!MatchesPreferences(
                    context.AdType,
                    context.LuggageSize,
                    context.PetsAllowed,
                    context.SmokingAllowed,
                    context.FlexiblePickup,
                    candidate.LuggageSize,
                    candidate.PetsAllowed,
                    candidate.SmokingAllowed,
                    candidate.FlexiblePickup))
            {
                continue;
            }

            var matchingOccurrence = futureOccurrences.FirstOrDefault(o =>
                MatchesDateRange(o.StartAtUtc, candidate.FromDate, candidate.ToDate, candidate.IsToDateWholeDay));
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

        var routePrefix = context.AdType == EAlertAdType.Offer ? "/transportoffers" : "/transportneeds";
        var contentKey = context.AdType == EAlertAdType.Offer
            ? NotificationContentKey.AlertMatchedOffer
            : NotificationContentKey.AlertMatchedNeed;

        var notifications = new List<NotificationRecipientPayload>(matchedByUser.Count);
        foreach (var (_, (candidate, occurrence)) in matchedByUser)
        {
            var template = new NotificationTemplate(
                contentKey,
                new Dictionary<string, string>
                {
                    ["originCity"] = originCity,
                    ["destinationCity"] = destinationCity,
                    ["startAtUtc"] = DateTime.SpecifyKind(occurrence.StartAtUtc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture),
                    ["price"] = context.Price.ToString("0.##", CultureInfo.InvariantCulture),
                    ["count"] = context.SeatOrPersonCount.ToString(CultureInfo.InvariantCulture),
                    ["adType"] = context.AdType.ToString()
                });
            var rendered = NotificationLocalizer.Render(template, candidate.PreferredLocale);

            notifications.Add(new NotificationRecipientPayload(
                candidate.UserId,
                candidate.Email,
                candidate.FullName,
                rendered.Title,
                rendered.Body,
                $"{routePrefix}/{occurrence.AdId}",
                Template: template,
                PreferredLocale: candidate.PreferredLocale));
        }

        await _notificationService.NotifyManyTemplatedAsync(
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

    public static bool MatchesDateRange(
        DateTime startAtUtc,
        DateTimeOffset? fromDate,
        DateTimeOffset? toDate,
        bool isToDateOnly = false)
    {
        var normalizedStart = AdFilterParams.ToUtc(startAtUtc);
        if (fromDate.HasValue && normalizedStart < fromDate.Value.UtcDateTime)
        {
            return false;
        }

        if (toDate.HasValue)
        {
            var (endBound, isExclusive) = ApiDateInput.GetToDateBound(toDate.Value, isToDateOnly);
            if (isExclusive ? normalizedStart >= endBound : normalizedStart > endBound)
            {
                return false;
            }
        }

        return true;
    }

    public static bool MatchesDateRange(
        DateTime startAtUtc,
        DateTime? fromDateUtc,
        DateTime? toDateUtc,
        bool isToDateWholeDay = false)
    {
        DateTimeOffset? fromOffset = fromDateUtc.HasValue
            ? new DateTimeOffset(AdFilterParams.ToUtc(fromDateUtc.Value), TimeSpan.Zero)
            : null;
        DateTimeOffset? toOffset = toDateUtc.HasValue
            ? new DateTimeOffset(AdFilterParams.ToUtc(toDateUtc.Value), TimeSpan.Zero)
            : null;

        return MatchesDateRange(startAtUtc, fromOffset, toOffset, isToDateWholeDay);
    }

    public static bool MatchesPreferences(
        EAlertAdType adType,
        ELuggageSize? adLuggage,
        bool? adPets,
        bool? adSmoking,
        bool? adFlexible,
        ELuggageSize? alertLuggage,
        bool? alertPets,
        bool? alertSmoking,
        bool? alertFlexible)
    {
        if (alertLuggage.HasValue)
        {
            if (!adLuggage.HasValue)
            {
                return false;
            }

            if (adType == EAlertAdType.Offer)
            {
                if (adLuggage.Value < alertLuggage.Value)
                {
                    return false;
                }
            }
            else if (adLuggage.Value != alertLuggage.Value)
            {
                return false;
            }
        }

        if (alertPets.HasValue && adPets != alertPets.Value)
        {
            return false;
        }

        if (alertSmoking.HasValue && adSmoking != alertSmoking.Value)
        {
            return false;
        }

        if (alertFlexible.HasValue && adFlexible != alertFlexible.Value)
        {
            return false;
        }

        return true;
    }

    private static void ApplyRequestToEntity(SavedAlert entity, ISavedAlertRequest request)
    {
        entity.AdType = ParseAdType(request.AdType);
        entity.OriginCity = NormalizeCity(request.OriginCity);
        entity.DestinationCity = NormalizeCity(request.DestinationCity);
        entity.FromDate = request.FromDate?.UtcDateTime;
        entity.ToDate = request.ToDate?.UtcDateTime;
        entity.IsToDateWholeDay = request.ToDate.HasValue && ApiDateInput.IsWholeDayToDate(
            request.ToDate.Value.Value,
            request.ToDate.Value.IsDateOnly);
        entity.MaxPrice = request.MaxPrice;
        entity.MinSeats = request.MinSeats;
        entity.LuggageSize = RidePreferenceHelper.ParseNullableLuggageSize(request.LuggageSize);
        entity.PetsAllowed = request.PetsAllowed;
        entity.SmokingAllowed = request.SmokingAllowed;
        entity.FlexiblePickup = request.FlexiblePickup;
    }

    private async Task<int> CountMatchingAdsAsync(
        SavedAlertModel model,
        bool isToDateWholeDay,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var adType = ParseAdType(model.AdType);
        var filter = ToAdFilterParams(model, isToDateWholeDay);

        var count = 0;
        if (adType is EAlertAdType.Offer or EAlertAdType.Any)
        {
            count += await _unitOfWork.TransportOffers.CountActiveAdsAsync(
                filterUserId: null,
                viewerUserId: userId,
                filter,
                excludeUserId: userId,
                cancellationToken);
        }

        if (adType is EAlertAdType.Need or EAlertAdType.Any)
        {
            count += await _unitOfWork.TransportNeeds.CountActiveAdsAsync(
                filterUserId: null,
                viewerUserId: userId,
                filter,
                excludeUserId: userId,
                maxPersonCount: null,
                cancellationToken);
        }

        return count;
    }

    private static async Task<List<TransportAdListModel>> FetchLeadingAdsAsync(
        Func<int, int, CancellationToken, Task<PagedResult<TransportAdListModel>>> fetchPage,
        int targetCount,
        CancellationToken cancellationToken)
    {
        var results = new List<TransportAdListModel>(targetCount);
        var page = 1;
        while (results.Count < targetCount)
        {
            var chunkSize = Math.Min(PaginationParams.MaxPageSize, targetCount - results.Count);
            var batch = await fetchPage(page, chunkSize, cancellationToken);
            if (batch.Items.Count == 0)
            {
                break;
            }

            results.AddRange(batch.Items);
            if (batch.Items.Count < chunkSize || results.Count >= batch.TotalCount)
            {
                break;
            }

            page++;
        }

        return results;
    }

    private static AdFilterParams ToAdFilterParams(SavedAlertModel alert, bool isToDateWholeDay) => new()
    {
        OriginCity = alert.OriginCity,
        DestinationCity = alert.DestinationCity,
        FromDate = alert.FromDate.HasValue
            ? new ApiDateInput(new DateTimeOffset(AdFilterParams.ToUtc(alert.FromDate.Value), TimeSpan.Zero), isDateOnly: false)
            : null,
        ToDate = alert.ToDate.HasValue
            ? new ApiDateInput(new DateTimeOffset(AdFilterParams.ToUtc(alert.ToDate.Value), TimeSpan.Zero), isDateOnly: isToDateWholeDay)
            : null,
        MaxPrice = alert.MaxPrice,
        MinSeats = alert.MinSeats,
        LuggageSize = alert.LuggageSize,
        PetsAllowed = alert.PetsAllowed,
        SmokingAllowed = alert.SmokingAllowed,
        FlexiblePickup = alert.FlexiblePickup,
        SortBy = "startAtAsc"
    };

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
        LuggageSize = entity.LuggageSize?.ToString(),
        PetsAllowed = entity.PetsAllowed,
        SmokingAllowed = entity.SmokingAllowed,
        FlexiblePickup = entity.FlexiblePickup,
        IsActive = entity.IsActive,
        CreatedAt = entity.CreatedAt
    };
}