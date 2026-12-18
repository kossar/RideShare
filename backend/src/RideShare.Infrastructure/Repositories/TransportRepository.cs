using Microsoft.EntityFrameworkCore;
using Npgsql;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;
using RideShare.Domain.ValueObjects;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;

namespace RideShare.Infrastructure.Repositories;

public class TransportRepository : BaseRepository<Transport>, ITransportRepository
{
    private static readonly SemaphoreSlim[] NonRelationalReviewReminderStripes =
        Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly IIdempotencyMutationState? _mutationState;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _decisionCutoff;
    private readonly TimeSpan _activeRideWindow;
    private readonly IFileStorageService? _fileStorageService;

    public TransportRepository(
        AppDbContext dbContext,
        IIdempotencyMutationState? mutationState = null,
        TimeProvider? timeProvider = null,
        PendingMatchTimingOptions? pendingMatchTimingOptions = null,
        RideCompletionOptions? rideCompletionOptions = null,
        IFileStorageService? fileStorageService = null) : base(dbContext)
    {
        _mutationState = mutationState;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _decisionCutoff = (pendingMatchTimingOptions ?? new PendingMatchTimingOptions()).ResolveDecisionCutoff();
        var gracePeriod = (rideCompletionOptions ?? new RideCompletionOptions()).GracePeriod;
        _activeRideWindow = gracePeriod < TimeSpan.Zero ? TimeSpan.Zero : gracePeriod;
        _fileStorageService = fileStorageService;
    }

    /// <summary>
    /// Accepted rides whose departure is later than this cutoff are still "active" (in progress):
    /// they have not yet been auto-completed by <see cref="RideCompletionBackgroundService"/>, so the
    /// schedule keeps them in the upcoming timeframe instead of the past one.
    /// </summary>
    private DateTime ResolveActiveRideCutoff(DateTime now) => now - _activeRideWindow;

    private static SemaphoreSlim GetNonRelationalReviewReminderStripe(Guid transportId) =>
        NonRelationalReviewReminderStripes[(transportId.GetHashCode() & int.MaxValue) % NonRelationalReviewReminderStripes.Length];

    public Task<PagedResult<TransportMatchModel>> GetMatchesForNeedAsync(
        Guid needId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable.Where(t => t.TransportNeedId == needId);
        return GetPagedMatchesAsync(
            query,
            onlySubmitterUserId,
            viewerUserId,
            page,
            pageSize,
            status,
            projectPassengerAsSubmitter: false,
            cancellationToken);
    }

    public Task<PagedResult<TransportMatchModel>> GetMatchesForOfferAsync(
        Guid offerId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        ETransportStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable.Where(t => t.TransportOfferId == offerId);
        return GetPagedMatchesAsync(
            query,
            onlySubmitterUserId,
            viewerUserId,
            page,
            pageSize,
            status,
            projectPassengerAsSubmitter: true,
            cancellationToken);
    }

    private async Task<PagedResult<TransportMatchModel>> GetPagedMatchesAsync(
        IQueryable<Transport> query,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        int page,
        int pageSize,
        ETransportStatus? status,
        bool projectPassengerAsSubmitter,
        CancellationToken cancellationToken)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        if (onlySubmitterUserId.HasValue)
        {
            var submitterId = onlySubmitterUserId.Value;
            query = projectPassengerAsSubmitter
                ? query.Where(t =>
                    t.TransportOffer != null && t.TransportOffer.UserId == t.UserId && t.TransportNeed != null
                        ? t.TransportNeed.UserId == submitterId
                        : t.UserId == submitterId)
                : query.Where(t => t.UserId == submitterId);
        }

        if (status.HasValue)
        {
            query = query.Where(t => t.Status == status.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<TransportMatchModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var pagedQuery = query
            .OrderBy(t => t.Status == ETransportStatus.Submitted ? 0 : t.Status == ETransportStatus.Accepted ? 1 : 2)
            .ThenByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip(skip)
            .Take(normalizedPageSize);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var items = await ProjectMatches(pagedQuery, viewerUserId, nowUtc, _decisionCutoff.TotalSeconds, projectPassengerAsSubmitter)
            .OrderBy(m => m.Status == "Submitted" ? 0 : m.Status == "Accepted" ? 1 : 2)
            .ThenByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .ToListAsync(cancellationToken);

        await PopulateMatchSegmentMetadataAsync(items, viewerUserId, cancellationToken);
        await UserReliabilityQueryHelper.PopulateMatchSubmitterReliabilityAsync(
            DbContext,
            items,
            nowUtc,
            cancellationToken);
        await UserReliabilityQueryHelper.PopulateMatchCoTravelerHistoryAsync(
            DbContext,
            items,
            viewerUserId,
            cancellationToken);
        ResolveMatchSubmitterAvatarUrls(items);

        return new PagedResult<TransportMatchModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public async Task<TransportMatchModel?> GetMatchDtoByIdAsync(
        Guid id,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.Id == id);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var dto = await ProjectMatches(query, viewerUserId, nowUtc, _decisionCutoff.TotalSeconds).FirstOrDefaultAsync(cancellationToken);
        if (dto != null)
        {
            await PopulateMatchSegmentMetadataAsync([dto], viewerUserId, cancellationToken);
            await UserReliabilityQueryHelper.PopulateMatchSubmitterReliabilityAsync(
                DbContext,
                [dto],
                nowUtc,
                cancellationToken);
            await UserReliabilityQueryHelper.PopulateMatchCoTravelerHistoryAsync(
                DbContext,
                [dto],
                viewerUserId,
                cancellationToken);
            ResolveMatchSubmitterAvatarUrls([dto]);
        }

        return dto;
    }

    public Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable
            .Include(t => t.TransportNeed)
            .Include(t => t.TransportOffer)
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
    }

    public async Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsNpgsql())
        {
            return;
        }

        if (transport.TransportOffer != null && transport.UserId == transport.TransportOffer.UserId)
        {
            await DbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"TransportNeed\" WHERE \"Id\" = {transport.TransportNeedId} FOR UPDATE",
                cancellationToken);

            if (transport.TransportOffer.IsAd)
            {
                await DbContext.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {transport.TransportOfferId} FOR UPDATE",
                    cancellationToken);
            }
        }
        else
        {
            await DbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"TransportOffer\" WHERE \"Id\" = {transport.TransportOfferId} FOR UPDATE",
                cancellationToken);
        }

        await DbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {transport.Id} FOR UPDATE",
            cancellationToken);

        // Reload tracked entities after acquiring the row locks so status/capacity reflect committed state.
        await DbContext.Entry(transport).ReloadAsync(cancellationToken);
        if (transport.TransportNeed != null)
        {
            await DbContext.Entry(transport.TransportNeed).ReloadAsync(cancellationToken);
        }

        if (transport.TransportOffer != null)
        {
            await DbContext.Entry(transport.TransportOffer).ReloadAsync(cancellationToken);
        }
    }

    public async Task<bool> TryTransitionDecisionStatusAsync(
        Transport transport,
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
        if (!DbContext.Database.IsRelational())
        {
            if (transport.IsDeleted || transport.Status != expectedStatus)
            {
                return false;
            }

            switch (newStatus)
            {
                case ETransportStatus.Accepted:
                    transport.Accept(respondedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime);
                    break;
                case ETransportStatus.Denied:
                    transport.Decline(respondedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime);
                    break;
                case ETransportStatus.Cancelled:
                    transport.Cancel(cancellationReason, cancelledByUserId, cancelledAtUtc, isLateCancellation ?? false);
                    break;
                case ETransportStatus.Completed:
                    transport.Complete();
                    break;
                case ETransportStatus.Expired:
                    transport.Expire();
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported decision status transition to '{newStatus}'.");
            }

            await DbContext.SaveChangesAsync(cancellationToken);
            return true;
        }

        var modifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            int updated;
            if (newStatus == ETransportStatus.Cancelled)
            {
                var lateCancel = isLateCancellation ?? false;
                var effectiveWasAccepted = wasAccepted ?? false;
                updated = await DbSet
                    .Where(t => t.Id == transport.Id && !t.IsDeleted && t.Status == expectedStatus)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(t => t.Status, newStatus)
                            .SetProperty(t => t.CancellationReason, cancellationReason)
                            .SetProperty(t => t.CancelledByUserId, cancelledByUserId)
                            .SetProperty(t => t.CancelledAt, cancelledAtUtc)
                            .SetProperty(t => t.IsLateCancellation, lateCancel)
                            .SetProperty(t => t.WasAccepted, t => wasAccepted.HasValue ? effectiveWasAccepted : t.WasAccepted)
                            .SetProperty(t => t.ModifiedAt, modifiedAtUtc),
                        cancellationToken);
            }
            else if (respondedAtUtc.HasValue)
            {
                var respondedAt = respondedAtUtc.Value;
                var effectiveWasAccepted = wasAccepted ?? false;
                updated = await DbSet
                    .Where(t => t.Id == transport.Id && !t.IsDeleted && t.Status == expectedStatus)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(t => t.Status, newStatus)
                            .SetProperty(t => t.RespondedAt, respondedAt)
                            .SetProperty(t => t.WasAccepted, t => wasAccepted.HasValue ? effectiveWasAccepted : t.WasAccepted)
                            .SetProperty(t => t.ModifiedAt, modifiedAtUtc),
                        cancellationToken);
            }
            else
            {
                updated = await DbSet
                    .Where(t => t.Id == transport.Id && !t.IsDeleted && t.Status == expectedStatus)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(t => t.Status, newStatus)
                            .SetProperty(t => t.ModifiedAt, modifiedAtUtc),
                        cancellationToken);
            }

            if (updated == 1)
            {
                _mutationState?.RecordWrite();
            }

            return updated == 1;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new UniqueConstraintViolationException(ex.ConstraintName, ex);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pgEx)
        {
            throw new UniqueConstraintViolationException(pgEx.ConstraintName, ex);
        }
    }

    public async Task<bool> TryCompleteAndClaimReviewRemindersAsync(
        Transport transport,
        DateTime completedAtUtc,
        DateTime reviewRemindersClaimedUntilUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            try
            {
                var updated = await DbSet
                    .Where(t => t.Id == transport.Id && !t.IsDeleted && t.Status == ETransportStatus.Accepted)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(t => t.Status, ETransportStatus.Completed)
                            .SetProperty(t => t.ReviewRemindersClaimedUntilUtc, reviewRemindersClaimedUntilUtc)
                            .SetProperty(t => t.ModifiedAt, completedAtUtc),
                        cancellationToken);
                if (updated == 1)
                {
                    _mutationState?.RecordWrite();
                }

                return updated == 1;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new UniqueConstraintViolationException(ex.ConstraintName, ex);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pgEx)
            {
                throw new UniqueConstraintViolationException(pgEx.ConstraintName, ex);
            }
        }

        var stripe = GetNonRelationalReviewReminderStripe(transport.Id);
        await stripe.WaitAsync(cancellationToken);
        try
        {
            await DbContext.Entry(transport).ReloadAsync(cancellationToken);
            if (transport.IsDeleted || transport.Status != ETransportStatus.Accepted)
            {
                return false;
            }

            transport.Complete(reviewRemindersClaimedUntilUtc);
            await DbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        finally
        {
            stripe.Release();
        }
    }

    public Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => t.Id == id
                        && t.TransportNeed != null
                        && t.TransportOffer != null)
            .Select(t => new TransportChatAccessInfo(
                t.Id,
                t.Status,
                t.TransportNeed!.UserId,
                t.TransportOffer!.UserId,
                t.TransportNeed.IsAd ? t.TransportNeedId : t.TransportOfferId,
                t.TransportNeed.IsAd))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => t.Id == id
                        && t.TransportNeed != null
                        && t.TransportOffer != null)
            .Select(t => new TransportReviewAccessInfo(
                t.Id,
                t.Status,
                t.TransportNeed!.UserId,
                t.TransportOffer!.UserId,
                t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
                t.TransportNeed.User == null || t.TransportNeed.User.IsDeleted,
                t.TransportOffer.User == null || t.TransportOffer.User.IsDeleted,
                t.TransportNeed.User != null ? (t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName).Trim() : null,
                t.TransportOffer.User != null ? (t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName).Trim() : null,
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : null)
                    : (t.TransportOffer.StartLocation != null ? t.TransportOffer.StartLocation.City : null),
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : null)
                    : (t.TransportOffer.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : null)))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task LockForReviewSubmissionAsync(Guid transportId, CancellationToken cancellationToken = default) =>
        LockTransportRowAsync(transportId, cancellationToken);

    public Task LockForShareLinkAsync(Guid transportId, CancellationToken cancellationToken = default) =>
        LockTransportRowAsync(transportId, cancellationToken);

    private async Task LockTransportRowAsync(Guid transportId, CancellationToken cancellationToken)
    {
        if (!DbContext.Database.IsNpgsql())
        {
            return;
        }

        await DbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Transports\" WHERE \"Id\" = {transportId} FOR UPDATE",
            cancellationToken);
    }

    public Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(
                t => t.TransportNeedId == needId
                     && t.UserId == userId
                     && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted),
                cancellationToken);
    }

    public Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(
                t => t.TransportOfferId == offerId
                     && t.UserId == userId
                     && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted),
                cancellationToken);
    }

    public Task<bool> HasOverlappingAcceptedMatchAsync(
        Guid userId,
        DateTime startAtUtc,
        TimeSpan conflictWindow,
        Guid? excludeOfferIdForDriver = null,
        CancellationToken cancellationToken = default) =>
        HasOverlappingAcceptedMatchAsync(
            userId,
            startAtUtc,
            conflictWindow,
            excludeOfferIdForDriver,
            excludeOfferId: null,
            excludeNeedId: null,
            cancellationToken: cancellationToken);

    public Task<bool> HasOverlappingAcceptedMatchAsync(
        Guid userId,
        DateTime startAtUtc,
        TimeSpan conflictWindow,
        Guid? excludeOfferIdForDriver,
        Guid? excludeOfferId,
        Guid? excludeNeedId,
        CancellationToken cancellationToken = default)
    {
        if (conflictWindow < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(conflictWindow), "Conflict window cannot be negative.");
        }

        var normalizedStartAtUtc = startAtUtc.Kind switch
        {
            DateTimeKind.Utc => startAtUtc,
            DateTimeKind.Local => startAtUtc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(startAtUtc, DateTimeKind.Utc)
        };
        var windowStartUtc = normalizedStartAtUtc - conflictWindow;
        var windowEndUtc = normalizedStartAtUtc + conflictWindow;

        var query = ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Accepted
                        && t.TransportNeed != null
                        && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null
                        && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= windowStartUtc
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= windowEndUtc);

        if (excludeOfferIdForDriver.HasValue)
        {
            var excludedDriverOfferId = excludeOfferIdForDriver.Value;
            query = query.Where(t => t.TransportOfferId != excludedDriverOfferId || t.TransportOffer!.UserId != userId);
        }

        if (excludeOfferId.HasValue)
        {
            var excludedOffer = excludeOfferId.Value;
            query = query.Where(t => t.TransportOfferId != excludedOffer);
        }

        if (excludeNeedId.HasValue)
        {
            var excludedNeed = excludeNeedId.Value;
            query = query.Where(t => t.TransportNeedId != excludedNeed);
        }

        return query.AnyAsync(cancellationToken);
    }

    public Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(
                t => t.TransportNeedId == needId
                     && t.Status == ETransportStatus.Accepted,
                cancellationToken);
    }

    public async Task<int?> GetAcceptedOfferSeatCountForNeedAsync(Guid needId, CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(t => t.TransportNeedId == needId
                        && t.Status == ETransportStatus.Accepted
                        && t.TransportOffer != null
                        && !t.TransportOffer.IsDeleted)
            .OrderBy(t => t.TransportOffer!.AvailableSeatCount)
            .Select(t => (int?)t.TransportOffer!.AvailableSeatCount)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<AcceptedNeedMatchInfo?> GetAcceptedMatchForNeedAsync(
        Guid needId,
        CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(t => t.TransportNeedId == needId
                        && t.Status == ETransportStatus.Accepted
                        && t.TransportOffer != null
                        && !t.TransportOffer.IsDeleted)
            .OrderBy(t => t.TransportOffer!.AvailableSeatCount)
            .Select(t => new AcceptedNeedMatchInfo(
                t.Id,
                t.TransportOfferId,
                t.TransportOffer!.IsAd,
                t.TransportOffer.AvailableSeatCount,
                t.PickupStopId,
                t.DropoffStopId,
                t.TransportOffer.UserId))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(t => t.TransportOfferId == offerId && t.Status == ETransportStatus.Accepted)
            .SumAsync(t => t.TransportNeed != null && !t.TransportNeed.IsDeleted ? t.TransportNeed.PersonCount : 0, cancellationToken);
    }

    public Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(
        Guid offerId,
        CancellationToken cancellationToken = default) =>
        GetAcceptedBookedSegmentsForOfferAsync(offerId, excludeTransportId: null, cancellationToken);

    public async Task<IReadOnlyList<BookedSegmentInfo>> GetAcceptedBookedSegmentsForOfferAsync(
        Guid offerId,
        Guid? excludeTransportId,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.TransportOfferId == offerId
                        && t.Status == ETransportStatus.Accepted
                        && t.TransportNeed != null
                        && !t.TransportNeed.IsDeleted);

        if (excludeTransportId.HasValue)
        {
            var excludedId = excludeTransportId.Value;
            query = query.Where(t => t.Id != excludedId);
        }

        return await query
            .Select(t => new BookedSegmentInfo(
                t.PickupStopId,
                t.DropoffStopId,
                t.TransportNeed!.PersonCount))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BookedSegmentInfo>> GetActiveBookedSegmentsForOfferAsync(
        Guid offerId,
        CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(t => t.TransportOfferId == offerId
                        && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                        && t.TransportNeed != null
                        && !t.TransportNeed.IsDeleted)
            .Select(t => new BookedSegmentInfo(
                t.PickupStopId,
                t.DropoffStopId,
                t.TransportNeed!.PersonCount))
            .ToListAsync(cancellationToken);
    }

    public async Task UpdateOfferActiveEstimatedPickupsAsync(
        Guid offerId,
        DateTime offerStartAtUtc,
        IReadOnlyList<RouteStopInfo> activeStops,
        CancellationToken cancellationToken = default)
    {
        var activeTransports = await Queryable
            .Where(t => t.TransportOfferId == offerId
                        && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                        && t.TransportNeed != null
                        && !t.TransportNeed.IsAd)
            .ToListAsync(cancellationToken);

        if (activeTransports.Count == 0)
        {
            return;
        }

        var offsetByStopId = activeStops.ToDictionary(s => s.Id, s => s.EstimatedOffsetMinutes);
        foreach (var t in activeTransports)
        {
            if (!t.PickupStopId.HasValue)
            {
                t.EstimatedPickupAt = offerStartAtUtc;
            }
            else if (offsetByStopId.TryGetValue(t.PickupStopId.Value, out var offset))
            {
                t.EstimatedPickupAt = offset.HasValue ? offerStartAtUtc.AddMinutes(offset.Value) : null;
            }
        }

        await DbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page,
        int pageSize,
        bool includePast = false,
        ScheduleTimeframeFilter? timeframe = null,
        ScheduleStatusFilter? status = null,
        bool needsReview = false,
        CancellationToken cancellationToken = default) =>
        GetSchedulePagedAsync(
            userId,
            page,
            pageSize,
            includePast,
            timeframe,
            status,
            needsReview,
            role: null,
            needsAction: false,
            cancellationToken);

    public Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page,
        int pageSize,
        bool includePast,
        ScheduleTimeframeFilter? timeframe,
        ScheduleStatusFilter? status,
        bool needsReview,
        ScheduleRoleFilter? role,
        CancellationToken cancellationToken = default) =>
        GetSchedulePagedAsync(
            userId,
            page,
            pageSize,
            includePast,
            timeframe,
            status,
            needsReview,
            role,
            needsAction: false,
            cancellationToken);

    public Task<int> GetScheduleNeedsActionCountAsync(
        Guid userId,
        ScheduleRoleFilter? role = null,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        return BuildNeedsActionScheduleQuery(userId, now, role).CountAsync(cancellationToken);
    }

    public async Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page,
        int pageSize,
        bool includePast,
        ScheduleTimeframeFilter? timeframe,
        ScheduleStatusFilter? status,
        bool needsReview,
        ScheduleRoleFilter? role,
        bool needsAction,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var activeCutoff = ResolveActiveRideCutoff(now);
        var effectiveTimeframe = timeframe
            ?? (status.HasValue || needsReview
                ? ScheduleTimeframeFilter.All
                : includePast
                    ? ScheduleTimeframeFilter.All
                    : ScheduleTimeframeFilter.Upcoming);

        if (needsAction)
        {
            if (needsReview
                || effectiveTimeframe == ScheduleTimeframeFilter.Past
                || (status.HasValue && status != ScheduleStatusFilter.Submitted))
            {
                return PaginationParams.EmptyResult<ScheduleItemModel>(normalizedPage, normalizedPageSize, 0);
            }

            var needsActionQuery = BuildNeedsActionScheduleQuery(userId, now, role);
            return await GetPagedMatchedScheduleAsync(
                needsActionQuery, userId, now, normalizedPage, normalizedPageSize, skip, includeReviewFlags: false, cancellationToken);
        }

        if (needsReview)
        {
            if (effectiveTimeframe == ScheduleTimeframeFilter.Upcoming
                || (status.HasValue && status != ScheduleStatusFilter.Accepted && status != ScheduleStatusFilter.Completed))
            {
                return PaginationParams.EmptyResult<ScheduleItemModel>(normalizedPage, normalizedPageSize, 0);
            }

            var reviewQuery = BuildFilteredMatchedScheduleQuery(userId, now, activeCutoff, effectiveTimeframe, status, needsReview: true, role);
            return await GetPagedMatchedScheduleAsync(
                reviewQuery, userId, now, normalizedPage, normalizedPageSize, skip, includeReviewFlags: true, cancellationToken);
        }

        if (status.HasValue)
        {
            if (status.Value == ScheduleStatusFilter.Open)
            {
                if (effectiveTimeframe == ScheduleTimeframeFilter.Past)
                {
                    return PaginationParams.EmptyResult<ScheduleItemModel>(normalizedPage, normalizedPageSize, 0);
                }

                return await GetPagedOpenScheduleAsync(userId, now, normalizedPage, normalizedPageSize, skip, role, cancellationToken);
            }

            var filteredQuery = BuildFilteredMatchedScheduleQuery(userId, now, activeCutoff, effectiveTimeframe, status, needsReview: false, role);
            return await GetPagedMatchedScheduleAsync(
                filteredQuery,
                userId,
                now,
                normalizedPage,
                normalizedPageSize,
                skip,
                includeReviewFlags: effectiveTimeframe != ScheduleTimeframeFilter.Upcoming,
                cancellationToken);
        }

        if (effectiveTimeframe == ScheduleTimeframeFilter.Past)
        {
            var pastOnlyQuery = BuildPastMatchedScheduleQuery(userId, now, activeCutoff, role);
            return await GetPagedMatchedScheduleAsync(
                pastOnlyQuery, userId, now, normalizedPage, normalizedPageSize, skip, includeReviewFlags: true, cancellationToken);
        }

        var upcomingMatchedQuery = BuildUpcomingMatchedScheduleQuery(userId, now, activeCutoff, role);
        var includeOpenNeeds = role != ScheduleRoleFilter.Driver;
        var includeOpenOffers = role != ScheduleRoleFilter.Passenger;
        var openNeedsQuery = includeOpenNeeds ? BuildOpenNeedsScheduleQuery(userId, now) : null;
        var openOffersQuery = includeOpenOffers ? BuildOpenOffersScheduleQuery(userId, now) : null;

        var upcomingMatchedCount = await upcomingMatchedQuery.CountAsync(cancellationToken);
        var openNeedsCount = openNeedsQuery != null ? await openNeedsQuery.CountAsync(cancellationToken) : 0;
        var openOffersCount = openOffersQuery != null ? await openOffersQuery.CountAsync(cancellationToken) : 0;
        var upcomingTotal = upcomingMatchedCount + openNeedsCount + openOffersCount;

        var pastMatchedQuery = effectiveTimeframe == ScheduleTimeframeFilter.All
            ? BuildPastMatchedScheduleQuery(userId, now, activeCutoff, role)
            : null;
        var pastTotal = pastMatchedQuery != null
            ? await pastMatchedQuery.CountAsync(cancellationToken)
            : 0;

        var totalCount = upcomingTotal + pastTotal;

        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<ScheduleItemModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var resultItems = new List<ScheduleItemModel>(normalizedPageSize);

        if (skip < upcomingTotal)
        {
            var upcomingTakeLimit = (int)Math.Min((long)upcomingTotal, (long)skip + normalizedPageSize);
            var upcomingMatched = upcomingMatchedCount > 0
                ? await ProjectMatchedScheduleItems(
                        upcomingMatchedQuery.Take(upcomingTakeLimit),
                        userId,
                        includeReviewFlags: false,
                        now,
                        _decisionCutoff.TotalSeconds)
                    .ToListAsync(cancellationToken)
                : [];
            var openNeeds = openNeedsQuery != null && openNeedsCount > 0
                ? await ProjectOpenNeedScheduleItems(openNeedsQuery.Take(upcomingTakeLimit))
                    .ToListAsync(cancellationToken)
                : [];
            var openOffers = openOffersQuery != null && openOffersCount > 0
                ? await ProjectOpenOfferScheduleItems(openOffersQuery.Take(upcomingTakeLimit))
                    .ToListAsync(cancellationToken)
                : [];

            var upcomingSlice = upcomingMatched
                .Concat(openNeeds)
                .Concat(openOffers)
                .OrderBy(x => x.StartAt)
                .ThenBy(x => x.Id)
                .Skip(skip)
                .Take(normalizedPageSize)
                .ToList();

            resultItems.AddRange(upcomingSlice);
        }

        if (pastMatchedQuery != null && resultItems.Count < normalizedPageSize && (long)skip + resultItems.Count < totalCount)
        {
            var pastSkip = Math.Max(0, skip - upcomingTotal);
            var pastTake = normalizedPageSize - resultItems.Count;

            var pastSlice = await ProjectMatchedScheduleItems(
                    pastMatchedQuery.Skip(pastSkip).Take(pastTake),
                    userId,
                    includeReviewFlags: true,
                    now,
                    _decisionCutoff.TotalSeconds)
                .ToListAsync(cancellationToken);

            resultItems.AddRange(pastSlice);
        }

        await PopulateScheduleSegmentMetadataAsync(resultItems, userId, cancellationToken);

        return new PagedResult<ScheduleItemModel>
        {
            Items = resultItems,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    private async Task<PagedResult<ScheduleItemModel>> GetPagedOpenScheduleAsync(
        Guid userId,
        DateTime now,
        int normalizedPage,
        int normalizedPageSize,
        int skip,
        ScheduleRoleFilter? role,
        CancellationToken cancellationToken)
    {
        var openNeedsQuery = role != ScheduleRoleFilter.Driver ? BuildOpenNeedsScheduleQuery(userId, now) : null;
        var openOffersQuery = role != ScheduleRoleFilter.Passenger ? BuildOpenOffersScheduleQuery(userId, now) : null;

        var openNeedsCount = openNeedsQuery != null ? await openNeedsQuery.CountAsync(cancellationToken) : 0;
        var openOffersCount = openOffersQuery != null ? await openOffersQuery.CountAsync(cancellationToken) : 0;
        var totalCount = openNeedsCount + openOffersCount;

        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<ScheduleItemModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var takeLimit = (int)Math.Min((long)totalCount, (long)skip + normalizedPageSize);
        var openNeeds = openNeedsQuery != null && openNeedsCount > 0
            ? await ProjectOpenNeedScheduleItems(openNeedsQuery.Take(takeLimit)).ToListAsync(cancellationToken)
            : [];
        var openOffers = openOffersQuery != null && openOffersCount > 0
            ? await ProjectOpenOfferScheduleItems(openOffersQuery.Take(takeLimit)).ToListAsync(cancellationToken)
            : [];

        var items = openNeeds
            .Concat(openOffers)
            .OrderBy(x => x.StartAt)
            .ThenBy(x => x.Id)
            .Skip(skip)
            .Take(normalizedPageSize)
            .ToList();

        return new PagedResult<ScheduleItemModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    private async Task<PagedResult<ScheduleItemModel>> GetPagedMatchedScheduleAsync(
        IQueryable<Transport> query,
        Guid userId,
        DateTime now,
        int normalizedPage,
        int normalizedPageSize,
        int skip,
        bool includeReviewFlags,
        CancellationToken cancellationToken)
    {
        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<ScheduleItemModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await ProjectMatchedScheduleItems(
                query.Skip(skip).Take(normalizedPageSize),
                userId,
                includeReviewFlags,
                now,
                _decisionCutoff.TotalSeconds)
            .ToListAsync(cancellationToken);

        await PopulateScheduleSegmentMetadataAsync(items, userId, cancellationToken);

        return new PagedResult<ScheduleItemModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    private IQueryable<Transport> BuildFilteredMatchedScheduleQuery(
        Guid userId,
        DateTime now,
        DateTime activeCutoff,
        ScheduleTimeframeFilter timeframe,
        ScheduleStatusFilter? status,
        bool needsReview,
        ScheduleRoleFilter? role)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId));

        query = ApplyScheduleRoleFilter(query, userId, role);

        if (needsReview)
        {
            query = status switch
            {
                ScheduleStatusFilter.Accepted => query.Where(t => t.Status == ETransportStatus.Accepted),
                ScheduleStatusFilter.Completed => query.Where(t => t.Status == ETransportStatus.Completed),
                _ => query.Where(t => t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)
            };

            var reviewCutoff = now.AddDays(-14);
            return query
                .Where(t => (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) <= now
                            && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) >= reviewCutoff
                            && !(t.Status == ETransportStatus.Accepted
                                 && !t.TransportNeed!.IsDeleted
                                 && !t.TransportOffer!.IsDeleted
                                 && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > activeCutoff)
                            && !t.Reviews!.Any(r => (!r.IsDeleted || r.IsModerated) && r.ReviewerId == userId))
                .OrderByDescending(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
                .ThenBy(t => t.Id);
        }

        if (status == ScheduleStatusFilter.CancelledOrDenied)
        {
            query = query.Where(t => t.Status == ETransportStatus.Cancelled || t.Status == ETransportStatus.Denied);
        }
        else if (status.HasValue)
        {
            var mappedStatus = MapTransportStatus(status.Value);
            query = query.Where(t => t.Status == mappedStatus);
        }

        if (timeframe == ScheduleTimeframeFilter.Upcoming
            && (status == ScheduleStatusFilter.Submitted || status == ScheduleStatusFilter.Accepted))
        {
            query = query.Where(t => !t.TransportNeed!.IsDeleted && !t.TransportOffer!.IsDeleted);
        }

        return timeframe switch
        {
            ScheduleTimeframeFilter.Upcoming => query
                .Where(t => (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > now
                            || (t.Status == ETransportStatus.Accepted
                                && !t.TransportNeed!.IsDeleted
                                && !t.TransportOffer!.IsDeleted
                                && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > activeCutoff))
                .OrderBy(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
                .ThenBy(t => t.Id),
            ScheduleTimeframeFilter.Past => query
                .Where(t => (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) <= now
                            && !(t.Status == ETransportStatus.Accepted
                                 && !t.TransportNeed!.IsDeleted
                                 && !t.TransportOffer!.IsDeleted
                                 && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > activeCutoff))
                .OrderByDescending(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
                .ThenBy(t => t.Id),
            _ => query
                .OrderByDescending(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
                .ThenBy(t => t.Id)
        };
    }

    private static ETransportStatus MapTransportStatus(ScheduleStatusFilter status) =>
        status switch
        {
            ScheduleStatusFilter.Submitted => ETransportStatus.Submitted,
            ScheduleStatusFilter.Accepted => ETransportStatus.Accepted,
            ScheduleStatusFilter.Denied => ETransportStatus.Denied,
            ScheduleStatusFilter.Completed => ETransportStatus.Completed,
            ScheduleStatusFilter.Cancelled => ETransportStatus.Cancelled,
            ScheduleStatusFilter.NoShow => ETransportStatus.NoShow,
            ScheduleStatusFilter.Expired => ETransportStatus.Expired,
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
        };

    private IQueryable<Transport> BuildNeedsActionScheduleQuery(Guid userId, DateTime now, ScheduleRoleFilter? role)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Submitted
                        && t.UserId != userId
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.IsAd ? t.TransportNeed.UserId == userId : t.TransportOffer.UserId == userId)
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > now);

        return ApplyScheduleRoleFilter(query, userId, role)
            .OrderBy(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
            .ThenBy(t => t.Id);
    }

    private IQueryable<Transport> BuildUpcomingMatchedScheduleQuery(
        Guid userId,
        DateTime now,
        DateTime activeCutoff,
        ScheduleRoleFilter? role)
    {
        // Submitted matches leave Upcoming at departure; Accepted rides stay visible while active
        // (until completed / no-show or past the auto-completion grace period after departure).
        var query = ReadOnlyQueryable
            .Where(t => t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && ((t.Status == ETransportStatus.Submitted
                             && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > now)
                            || (t.Status == ETransportStatus.Accepted
                                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > activeCutoff)));

        return ApplyScheduleRoleFilter(query, userId, role)
            .OrderBy(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
            .ThenBy(t => t.Id);
    }

    private IQueryable<TransportNeed> BuildOpenNeedsScheduleQuery(Guid userId, DateTime now)
    {
        return ReadOnlyQueryableFor<TransportNeed>()
            .Where(tn => tn.IsAd
                         && tn.UserId == userId
                         && tn.StartAt > now
                         && !tn.Transports!.Any(t =>
                             !t.IsDeleted && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)))
            .OrderBy(tn => tn.StartAt)
            .ThenBy(tn => tn.Id);
    }

    private IQueryable<TransportOffer> BuildOpenOffersScheduleQuery(Guid userId, DateTime now)
    {
        return ReadOnlyQueryableFor<TransportOffer>()
            .Where(to => to.IsAd
                         && to.UserId == userId
                         && to.StartAt > now
                         && !to.Transports!.Any(t =>
                             !t.IsDeleted && (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)))
            .OrderBy(to => to.StartAt)
            .ThenBy(to => to.Id);
    }

    private IQueryable<Transport> BuildPastMatchedScheduleQuery(
        Guid userId,
        DateTime now,
        DateTime activeCutoff,
        ScheduleRoleFilter? role)
    {
        // Active Accepted rides (departure later than activeCutoff, ads still live) are listed in Upcoming
        // instead; accepted rides on hidden/deleted ads stay in history so they never disappear.
        var query = ReadOnlyQueryable
            .Where(t => ((t.Status == ETransportStatus.Accepted
                          && ((t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) <= activeCutoff
                              || t.TransportNeed!.IsDeleted
                              || t.TransportOffer!.IsDeleted))
                         || t.Status == ETransportStatus.Completed
                         || t.Status == ETransportStatus.NoShow
                         || t.Status == ETransportStatus.Expired)
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= now);

        return ApplyScheduleRoleFilter(query, userId, role)
            .OrderByDescending(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
            .ThenBy(t => t.Id);
    }

    private static IQueryable<Transport> ApplyScheduleRoleFilter(
        IQueryable<Transport> query,
        Guid userId,
        ScheduleRoleFilter? role) =>
        role switch
        {
            ScheduleRoleFilter.Passenger => query.Where(t => t.TransportNeed!.UserId == userId),
            ScheduleRoleFilter.Driver => query.Where(t => t.TransportOffer!.UserId == userId),
            _ => query
        };

    private static IQueryable<ScheduleItemModel> ProjectMatchedScheduleItems(
        IQueryable<Transport> query,
        Guid userId,
        bool includeReviewFlags,
        DateTime utcNow,
        double decisionCutoffSeconds)
    {
        var noShowCutoff = utcNow.AddHours(-24);
        var disputeCutoff = utcNow.AddHours(-48);
        var reviewCutoff = utcNow.AddDays(-14);
        var confirmLatestStartAt = utcNow.Add(RideCheckIn.ConfirmationBeforeDepartureWindow);
        var checkInLatestStartAt = utcNow.Add(RideCheckIn.BeforeDepartureWindow);
        var checkInEarliestStartAt = utcNow.Subtract(RideCheckIn.AfterDepartureGraceWindow);
        var liveLocLatestStartAt = utcNow.Add(LiveDriverLocation.BeforeDepartureWindow);
        var liveLocEarliestStartAt = utcNow.Subtract(LiveDriverLocation.AfterDepartureGraceWindow);
        return query.Select(t => new ScheduleItemModel
        {
            Id = t.Id,
            TargetAdId = t.TransportNeed!.IsAd ? t.TransportNeedId : t.TransportOfferId,
            TransportNeedId = t.TransportNeedId,
            TransportOfferId = t.TransportOfferId,
            TargetAdType = t.TransportNeed.IsAd ? "Need" : "Offer",
            Role = t.TransportNeed.UserId == userId ? "Passenger" : "Driver",
            Status = t.Status.ToString(),
            OriginCity = t.TransportNeed.IsAd
                ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
            OriginAddress = (t.Status == ETransportStatus.Accepted
                             || t.Status == ETransportStatus.Completed
                             || t.Status == ETransportStatus.NoShow
                             || (t.TransportNeed.IsAd ? t.TransportNeed.UserId == userId : t.TransportOffer!.UserId == userId))
                ? (t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.Address : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.Address : string.Empty))
                : string.Empty,
            DestinationCity = t.TransportNeed.IsAd
                ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
            DestinationAddress = (t.Status == ETransportStatus.Accepted
                                  || t.Status == ETransportStatus.Completed
                                  || t.Status == ETransportStatus.NoShow
                                  || (t.TransportNeed.IsAd ? t.TransportNeed.UserId == userId : t.TransportOffer!.UserId == userId))
                ? (t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.Address : string.Empty)
                    : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.Address : string.Empty))
                : string.Empty,
            StartAt = t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
            DecisionCutoffAtUtc = t.Status == ETransportStatus.Submitted
                ? (DateTime?)(t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt).AddSeconds(-decisionCutoffSeconds)
                : null,
            Price = t.TransportNeed.IsAd ? t.TransportOffer!.Price : t.TransportNeed.Price,
            AcceptedPaymentMethods = PaymentMethodHelper.ToMethodNames(
                t.TransportOffer != null && t.TransportOffer.AcceptsCash,
                t.TransportOffer != null && t.TransportOffer.AcceptsBankTransfer),
            PaymentInstructions = t.TransportOffer != null
                                  && (t.TransportOffer.UserId == userId
                                      || t.Status == ETransportStatus.Accepted
                                      || t.Status == ETransportStatus.Completed)
                ? t.TransportOffer.PaymentInstructions
                : null,
            SeatCount = t.TransportNeed.PersonCount,
            CounterpartUserId = t.TransportNeed.UserId == userId
                ? t.TransportOffer!.UserId
                : t.TransportNeed.UserId,
            CounterpartName = t.TransportNeed.UserId == userId
                ? (t.TransportOffer!.User != null ? t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName : null)
                : (t.TransportNeed.User != null ? t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName : null),
            CounterpartPhoneNumber = (t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)
                ? (t.TransportNeed.UserId == userId
                    ? (t.TransportOffer!.User != null ? t.TransportOffer.User.PhoneNumber : null)
                    : (t.TransportNeed.User != null ? t.TransportNeed.User.PhoneNumber : null))
                : null,
            Vehicle = (t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)
                      && t.TransportOffer != null
                      && t.TransportOffer.Vehicle != null
                ? new MaskedVehicleModel
                {
                    Id = t.TransportOffer.Vehicle.Id,
                    Make = t.TransportOffer.Vehicle.Make,
                    Model = t.TransportOffer.Vehicle.Model,
                    Color = t.TransportOffer.Vehicle.Color,
                    DefaultSeatCount = t.TransportOffer.Vehicle.DefaultSeatCount,
                    Number = t.TransportOffer.Vehicle.Number
                }
                : null,
            CancellationReason = t.Status == ETransportStatus.Cancelled ? t.CancellationReason : null,
            NoShowReason = t.Status == ETransportStatus.NoShow ? t.NoShowReason : null,
            UnreadMessageCount = t.ChatMessages!.Count(m => !m.IsDeleted && m.SenderId != userId && m.ReadAt == null),
            CanDecide = t.Status == ETransportStatus.Submitted
                        && t.UserId != userId
                        && !t.TransportNeed.IsDeleted
                        && !t.TransportOffer!.IsDeleted
                        && (t.TransportNeed.IsAd ? t.TransportNeed.UserId == userId : t.TransportOffer.UserId == userId)
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > utcNow,
            HasReviewed = includeReviewFlags && t.Reviews!.Any(r => !r.IsDeleted && r.ReviewerId == userId),
            CanReview = includeReviewFlags
                        && (t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)
                        && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow
                        && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= reviewCutoff
                        && !t.Reviews!.Any(r => (!r.IsDeleted || r.IsModerated) && r.ReviewerId == userId),
            CanComplete = t.Status == ETransportStatus.Accepted
                          && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow,
            CanReportNoShow = t.Status == ETransportStatus.Accepted
                              && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow
                              && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= noShowCutoff,
            CanDisputeNoShow = t.Status == ETransportStatus.NoShow
                               && t.NoShowReportedByUserId != null
                               && t.NoShowReportedByUserId != userId
                               && t.NoShowReportedAt != null
                               && t.NoShowReportedAt.Value >= disputeCutoff
                               && t.Reports!.Any(r =>
                                   !r.IsDeleted
                                   && r.Category == EReportCategory.NoShow
                                   && r.Status == EReportStatus.Open
                                   && r.DisputedAt == null),
            HasDisputedNoShow = t.Status == ETransportStatus.NoShow
                                && t.Reports!.Any(r =>
                                    !r.IsDeleted
                                    && r.Category == EReportCategory.NoShow
                                    && r.Status == EReportStatus.Open
                                    && r.DisputedAt != null),
            CanConfirmAttendance = t.Status == ETransportStatus.Accepted
                                   && !t.TransportNeed.IsDeleted
                                   && !t.TransportOffer!.IsDeleted
                                   && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= confirmLatestStartAt
                                   && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= checkInEarliestStartAt,
            CanCheckIn = t.Status == ETransportStatus.Accepted
                         && !t.TransportNeed.IsDeleted
                         && !t.TransportOffer!.IsDeleted
                         && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= checkInLatestStartAt
                         && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= checkInEarliestStartAt,
            DriverCheckIn = new RideCheckInModel
            {
                Status = t.DriverCheckInStatus.ToString(),
                DelayMinutes = t.DriverCheckInDelayMinutes,
                UpdatedAtUtc = t.DriverCheckInUpdatedAtUtc
            },
            PassengerCheckIn = new RideCheckInModel
            {
                Status = t.PassengerCheckInStatus.ToString(),
                DelayMinutes = t.PassengerCheckInDelayMinutes,
                UpdatedAtUtc = t.PassengerCheckInUpdatedAtUtc
            },
            CanShareLiveLocation = t.Status == ETransportStatus.Accepted
                                   && !t.TransportNeed.IsDeleted
                                   && !t.TransportOffer!.IsDeleted
                                   && t.TransportOffer.User != null
                                   && !t.TransportOffer.User.IsDeleted
                                   && t.TransportOffer.UserId == userId
                                   && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= liveLocLatestStartAt
                                   && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= liveLocEarliestStartAt,
            LiveLocation = t.Status == ETransportStatus.Accepted
                           && !t.TransportNeed.IsDeleted
                           && !t.TransportOffer!.IsDeleted
                           && t.TransportOffer.User != null
                           && !t.TransportOffer.User.IsDeleted
                           && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= liveLocLatestStartAt
                           && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= liveLocEarliestStartAt
                           && t.TransportOffer.LiveLatitude != null
                           && t.TransportOffer.LiveLongitude != null
                           && t.TransportOffer.LiveLocationUpdatedAtUtc != null
                           && t.TransportOffer.LiveLocationExpiresAtUtc != null
                           && t.TransportOffer.LiveLocationExpiresAtUtc > utcNow
                ? new LiveLocationModel
                {
                    Latitude = t.TransportOffer.LiveLatitude.Value,
                    Longitude = t.TransportOffer.LiveLongitude.Value,
                    Heading = t.TransportOffer.LiveHeading,
                    UpdatedAtUtc = t.TransportOffer.LiveLocationUpdatedAtUtc.Value,
                    ExpiresAtUtc = t.TransportOffer.LiveLocationExpiresAtUtc.Value
                }
                : null
        });
    }

    private static IQueryable<ScheduleItemModel> ProjectOpenNeedScheduleItems(IQueryable<TransportNeed> query)
    {
        return query.Select(tn => new ScheduleItemModel
        {
            Id = tn.Id,
            TargetAdId = tn.Id,
            TransportNeedId = tn.Id,
            TransportOfferId = null,
            TargetAdType = "Need",
            Role = "Passenger",
            Status = "Open",
            OriginCity = tn.StartLocation != null ? tn.StartLocation.City : string.Empty,
            OriginAddress = tn.StartLocation != null ? tn.StartLocation.Address : string.Empty,
            DestinationCity = tn.DestinationLocation != null ? tn.DestinationLocation.City : string.Empty,
            DestinationAddress = tn.DestinationLocation != null ? tn.DestinationLocation.Address : string.Empty,
            StartAt = tn.StartAt,
            Price = tn.Price,
            AcceptedPaymentMethods = new List<string>(),
            PaymentInstructions = null,
            SeatCount = tn.PersonCount,
            CounterpartUserId = null,
            CounterpartName = null,
            CounterpartPhoneNumber = null,
            Vehicle = null,
            CanDecide = false
        });
    }

    private static IQueryable<ScheduleItemModel> ProjectOpenOfferScheduleItems(IQueryable<TransportOffer> query)
    {
        return query.Select(to => new ScheduleItemModel
        {
            Id = to.Id,
            TargetAdId = to.Id,
            TransportOfferId = to.Id,
            TargetAdType = "Offer",
            Role = "Driver",
            Status = "Open",
            OriginCity = to.StartLocation != null ? to.StartLocation.City : string.Empty,
            OriginAddress = to.StartLocation != null ? to.StartLocation.Address : string.Empty,
            DestinationCity = to.DestinationLocation != null ? to.DestinationLocation.City : string.Empty,
            DestinationAddress = to.DestinationLocation != null ? to.DestinationLocation.Address : string.Empty,
            StartAt = to.StartAt,
            Price = to.Price,
            AcceptedPaymentMethods = PaymentMethodHelper.ToMethodNames(to.AcceptsCash, to.AcceptsBankTransfer),
            PaymentInstructions = to.PaymentInstructions,
            SeatCount = to.AvailableSeatCount,
            CounterpartUserId = null,
            CounterpartName = null,
            CounterpartPhoneNumber = null,
            Vehicle = null,
            CanDecide = false
        });
    }

    public async Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(
        DateTime cutoffUtc,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Accepted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= cutoffUtc)
            .OrderBy(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
            .ThenBy(t => t.Id)
            .Take(batchSize);

        return await ProjectDueCompletionInfo(query).ToListAsync(cancellationToken);
    }

    public Task<DueRideCompletionInfo?> GetDueCompletionInfoByIdAsync(
        Guid transportId,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.Id == transportId
                        && t.TransportNeed != null
                        && t.TransportOffer != null);

        return ProjectDueCompletionInfo(query).FirstOrDefaultAsync(cancellationToken);
    }

    private static IQueryable<DueRideCompletionInfo> ProjectDueCompletionInfo(IQueryable<Transport> query)
    {
        return query.Select(t => new DueRideCompletionInfo(
            t.Id,
            t.TransportNeed!.UserId,
            t.TransportNeed.User != null ? t.TransportNeed.User.Email : null,
            t.TransportNeed.User != null ? (t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName).Trim() : string.Empty,
            t.TransportNeed.User == null || t.TransportNeed.User.IsDeleted,
            t.TransportOffer!.UserId,
            t.TransportOffer.User != null ? t.TransportOffer.User.Email : null,
            t.TransportOffer.User != null ? (t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName).Trim() : string.Empty,
            t.TransportOffer.User == null || t.TransportOffer.User.IsDeleted,
            t.TransportNeed.IsAd
                ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                : (t.TransportOffer.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
            t.TransportNeed.IsAd
                ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                : (t.TransportOffer.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
            t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
            t.TransportNeedId,
            t.TransportOfferId));
    }

    private async Task<bool> ExecuteNonRelationalReviewReminderMutationAsync(
        Guid transportId,
        Func<Task<Transport?>> findAsync,
        Func<Transport, bool> isEligible,
        Action<Transport> apply,
        CancellationToken cancellationToken)
    {
        var stripe = GetNonRelationalReviewReminderStripe(transportId);
        await stripe.WaitAsync(cancellationToken);
        try
        {
            var entity = await findAsync();
            if (entity == null)
            {
                return false;
            }

            if (DbContext.Entry(entity).State == EntityState.Unchanged)
            {
                await DbContext.Entry(entity).ReloadAsync(cancellationToken);
                if (entity.IsDeleted || !isEligible(entity))
                {
                    return false;
                }
            }

            apply(entity);
            try
            {
                await DbContext.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch
            {
                DbContext.Entry(entity).State = EntityState.Detached;
                throw;
            }
        }
        finally
        {
            stripe.Release();
        }
    }

    public Task<bool> TryMarkAsCompletedAsync(
        Guid transportId,
        DateTime completedAtUtc,
        CancellationToken cancellationToken = default) =>
        TryMarkAsCompletedAsync(transportId, completedAtUtc, reviewRemindersClaimedUntilUtc: null, cancellationToken);

    public async Task<bool> TryMarkAsCompletedAsync(
        Guid transportId,
        DateTime completedAtUtc,
        DateTime? reviewRemindersClaimedUntilUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            var updated = await DbSet
                .Where(t => t.Id == transportId && !t.IsDeleted && t.Status == ETransportStatus.Accepted)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.Status, ETransportStatus.Completed)
                        .SetProperty(t => t.ReviewRemindersClaimedUntilUtc, reviewRemindersClaimedUntilUtc)
                        .SetProperty(t => t.ModifiedAt, completedAtUtc),
                    cancellationToken);
            if (updated == 1)
            {
                _mutationState?.RecordWrite();
            }

            return updated == 1;
        }

        return await ExecuteNonRelationalReviewReminderMutationAsync(
            transportId,
            () => Queryable.FirstOrDefaultAsync(t => t.Id == transportId && t.Status == ETransportStatus.Accepted, cancellationToken),
            entity => entity.Status == ETransportStatus.Accepted,
            entity => entity.Complete(reviewRemindersClaimedUntilUtc),
            cancellationToken);
    }

    public Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(
        int batchSize,
        CancellationToken cancellationToken = default) =>
        GetPendingReviewRemindersAsync(_timeProvider.GetUtcNow().UtcDateTime, batchSize, cancellationToken);

    public async Task<IReadOnlyList<DueRideCompletionInfo>> GetPendingReviewRemindersAsync(
        DateTime utcNow,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Completed
                        && t.ReviewRemindersProcessedAt == null
                        && (t.ReviewRemindersClaimedUntilUtc == null || t.ReviewRemindersClaimedUntilUtc <= utcNow)
                        && t.TransportNeed != null
                        && t.TransportOffer != null)
            .OrderBy(t => t.ModifiedAt ?? t.CreatedAt)
            .ThenBy(t => t.Id)
            .Take(batchSize);

        return await ProjectDueCompletionInfo(query).ToListAsync(cancellationToken);
    }

    public async Task<bool> TryClaimReviewRemindersAsync(
        Guid transportId,
        DateTime utcNow,
        DateTime leaseUntilUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            var updated = await DbSet
                .Where(t => t.Id == transportId
                            && !t.IsDeleted
                            && t.Status == ETransportStatus.Completed
                            && t.ReviewRemindersProcessedAt == null
                            && (t.ReviewRemindersClaimedUntilUtc == null || t.ReviewRemindersClaimedUntilUtc <= utcNow))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(t => t.ReviewRemindersClaimedUntilUtc, leaseUntilUtc),
                    cancellationToken);
            return updated == 1;
        }

        return await ExecuteNonRelationalReviewReminderMutationAsync(
            transportId,
            () => Queryable.FirstOrDefaultAsync(
                t => t.Id == transportId
                     && t.Status == ETransportStatus.Completed
                     && t.ReviewRemindersProcessedAt == null
                     && (t.ReviewRemindersClaimedUntilUtc == null || t.ReviewRemindersClaimedUntilUtc <= utcNow),
                cancellationToken),
            entity => entity.Status == ETransportStatus.Completed
                      && entity.ReviewRemindersProcessedAt == null
                      && (entity.ReviewRemindersClaimedUntilUtc == null || entity.ReviewRemindersClaimedUntilUtc <= utcNow),
            entity => entity.TryClaimReviewReminders(utcNow, leaseUntilUtc),
            cancellationToken);
    }

    public async Task ReleaseReviewRemindersClaimAsync(
        Guid transportId,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            await DbSet
                .Where(t => t.Id == transportId && !t.IsDeleted && t.ReviewRemindersProcessedAt == null)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(t => t.ReviewRemindersClaimedUntilUtc, (DateTime?)null),
                    cancellationToken);
            return;
        }

        await ExecuteNonRelationalReviewReminderMutationAsync(
            transportId,
            () => Queryable.FirstOrDefaultAsync(
                t => t.Id == transportId && t.ReviewRemindersProcessedAt == null && t.ReviewRemindersClaimedUntilUtc != null,
                cancellationToken),
            entity => entity.ReviewRemindersProcessedAt == null && entity.ReviewRemindersClaimedUntilUtc != null,
            entity => entity.ReleaseReviewRemindersClaim(),
            cancellationToken);
    }

    public async Task MarkReviewRemindersProcessedAsync(
        Guid transportId,
        DateTime processedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            await DbSet
                .Where(t => t.Id == transportId && !t.IsDeleted && t.ReviewRemindersProcessedAt == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.ReviewRemindersProcessedAt, processedAtUtc)
                        .SetProperty(t => t.ReviewRemindersClaimedUntilUtc, (DateTime?)null),
                    cancellationToken);
            return;
        }

        await ExecuteNonRelationalReviewReminderMutationAsync(
            transportId,
            () => Queryable.FirstOrDefaultAsync(t => t.Id == transportId && t.ReviewRemindersProcessedAt == null, cancellationToken),
            entity => entity.ReviewRemindersProcessedAt == null,
            entity => entity.MarkReviewRemindersProcessed(processedAtUtc),
            cancellationToken);
    }

    public async Task<bool> TryReportNoShowAsync(
        Transport transport,
        ETransportStatus expectedStatus,
        Guid reportedByUserId,
        DateTime reportedAtUtc,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsRelational())
        {
            if (transport.IsDeleted || transport.Status != expectedStatus)
            {
                return false;
            }

            transport.ReportNoShow(reportedByUserId, reportedAtUtc, reason);
            await DbContext.SaveChangesAsync(cancellationToken);
            return true;
        }

        var updated = await DbSet
            .Where(t => t.Id == transport.Id && !t.IsDeleted && t.Status == expectedStatus)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.Status, ETransportStatus.NoShow)
                    .SetProperty(t => t.NoShowReportedByUserId, reportedByUserId)
                    .SetProperty(t => t.NoShowReportedAt, reportedAtUtc)
                    .SetProperty(t => t.NoShowReason, reason)
                    .SetProperty(t => t.ModifiedAt, reportedAtUtc),
                cancellationToken);
        if (updated == 1)
        {
            _mutationState?.RecordWrite();
        }

        return updated == 1;
    }

    public async Task<IReadOnlyList<OverdueSubmittedMatchInfo>> GetOverdueSubmittedAsync(
        DateTime utcNow,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        var normalizedCutoffUtc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return await ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Submitted
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= normalizedCutoffUtc)
            .OrderBy(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
            .ThenBy(t => t.Id)
            .Take(batchSize)
            .Select(t => new OverdueSubmittedMatchInfo(
                t.Id,
                t.UserId,
                t.User != null ? t.User.Email : null,
                t.User != null ? (t.User.FirstName + " " + t.User.LastName).Trim() : string.Empty,
                t.User == null || t.User.IsDeleted,
                t.TransportNeed!.UserId,
                t.TransportOffer!.UserId,
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
                t.TransportNeedId,
                t.TransportOfferId))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> TryMarkAsExpiredAsync(
        Guid transportId,
        DateTime expiredAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (DbContext.Database.IsRelational())
        {
            var updated = await DbSet
                .Where(t => t.Id == transportId && !t.IsDeleted && t.Status == ETransportStatus.Submitted)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.Status, ETransportStatus.Expired)
                        .SetProperty(t => t.ModifiedAt, expiredAtUtc),
                    cancellationToken);
            if (updated == 1)
            {
                _mutationState?.RecordWrite();
            }

            return updated == 1;
        }

        var entity = await Queryable
            .FirstOrDefaultAsync(t => t.Id == transportId && t.Status == ETransportStatus.Submitted, cancellationToken);
        if (entity == null)
        {
            return false;
        }

        entity.Expire();
        await DbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public Task<int> GetCompletedRidesCountForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        return ReadOnlyQueryable
            .Where(t => t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && (t.Status == ETransportStatus.Completed
                            || (t.Status == ETransportStatus.Accepted
                                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= now)))
            .CountAsync(cancellationToken);
    }

    public Task<int> GetPriorCompletedRidesCountAsync(
        Guid viewerUserId,
        Guid counterpartUserId,
        CancellationToken cancellationToken = default) =>
        UserReliabilityQueryHelper.GetPriorCompletedRidesCountAsync(
            DbContext,
            viewerUserId,
            counterpartUserId,
            cancellationToken);

    private sealed record FrequentRouteSample(
        string Role,
        string SourceAdType,
        Guid SourceAdId,
        Guid? OriginLocationId,
        string OriginCity,
        string? OriginAddress,
        Guid? DestinationLocationId,
        string DestinationCity,
        string? DestinationAddress,
        decimal Price,
        int Seats,
        DateTime StartAt,
        DateTime CreatedAt);

    public async Task<IReadOnlyList<FrequentRouteModel>> GetFrequentRoutesAsync(
        Guid userId,
        int maxCount = 3,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || maxCount <= 0)
        {
            return Array.Empty<FrequentRouteModel>();
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        const int maxPerSource = 200;

        var pastOffers = await ReadOnlyQueryableFor<TransportOffer>()
            .Where(o => o.UserId == userId
                        && o.IsAd
                        && o.StartAt <= now
                        && o.StartLocation != null
                        && o.DestinationLocation != null)
            .OrderByDescending(o => o.StartAt)
            .ThenByDescending(o => o.CreatedAt)
            .Take(maxPerSource)
            .Select(o => new FrequentRouteSample(
                "Driver",
                "Offer",
                o.Id,
                o.StartLocationId,
                o.StartLocation!.City,
                o.StartLocation.Address,
                o.DestinationLocationId,
                o.DestinationLocation!.City,
                o.DestinationLocation.Address,
                o.Price,
                o.AvailableSeatCount,
                o.StartAt,
                o.CreatedAt))
            .ToListAsync(cancellationToken);

        var pastNeeds = await ReadOnlyQueryableFor<TransportNeed>()
            .Where(n => n.UserId == userId
                        && n.IsAd
                        && n.StartAt <= now
                        && n.StartLocation != null
                        && n.DestinationLocation != null)
            .OrderByDescending(n => n.StartAt)
            .ThenByDescending(n => n.CreatedAt)
            .Take(maxPerSource)
            .Select(n => new FrequentRouteSample(
                "Passenger",
                "Need",
                n.Id,
                n.StartLocationId,
                n.StartLocation!.City,
                n.StartLocation.Address,
                n.DestinationLocationId,
                n.DestinationLocation!.City,
                n.DestinationLocation.Address,
                n.Price,
                n.PersonCount,
                n.StartAt,
                n.CreatedAt))
            .ToListAsync(cancellationToken);

        var completedRides = await ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Completed
                        && t.TransportNeed != null
                        && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null
                        && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && t.TransportNeed.StartLocation != null
                        && t.TransportNeed.DestinationLocation != null
                        && t.TransportOffer.StartLocation != null
                        && t.TransportOffer.DestinationLocation != null)
            .OrderByDescending(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
            .ThenByDescending(t => t.CreatedAt)
            .Take(maxPerSource)
            .Select(t => new
            {
                IsDriver = t.TransportOffer!.UserId == userId,
                IsPassenger = t.TransportNeed!.UserId == userId,
                OfferId = t.TransportOfferId,
                OfferStartLocationId = t.TransportOffer.StartLocationId,
                OfferStartCity = t.TransportOffer.StartLocation!.City,
                OfferStartAddress = t.TransportOffer.StartLocation.Address,
                OfferDestLocationId = t.TransportOffer.DestinationLocationId,
                OfferDestCity = t.TransportOffer.DestinationLocation!.City,
                OfferDestAddress = t.TransportOffer.DestinationLocation.Address,
                OfferPrice = t.TransportOffer.Price,
                OfferSeats = t.TransportOffer.AvailableSeatCount,
                OfferCreatedAt = t.TransportOffer.CreatedAt,
                NeedId = t.TransportNeedId,
                NeedStartLocationId = t.TransportNeed.StartLocationId,
                NeedStartCity = t.TransportNeed.StartLocation!.City,
                NeedStartAddress = t.TransportNeed.StartLocation.Address,
                NeedDestLocationId = t.TransportNeed.DestinationLocationId,
                NeedDestCity = t.TransportNeed.DestinationLocation!.City,
                NeedDestAddress = t.TransportNeed.DestinationLocation.Address,
                NeedPrice = t.TransportNeed.Price,
                NeedSeats = t.TransportNeed.PersonCount,
                NeedCreatedAt = t.TransportNeed.CreatedAt,
                StartAt = t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt
            })
            .ToListAsync(cancellationToken);

        var deduped = new Dictionary<(string SourceAdType, Guid SourceAdId), FrequentRouteSample>();
        foreach (var offer in pastOffers)
        {
            deduped.TryAdd((offer.SourceAdType, offer.SourceAdId), offer);
        }

        foreach (var need in pastNeeds)
        {
            deduped.TryAdd((need.SourceAdType, need.SourceAdId), need);
        }

        foreach (var ride in completedRides)
        {
            if (ride.IsDriver)
            {
                deduped.TryAdd(
                    ("Offer", ride.OfferId),
                    new FrequentRouteSample(
                        "Driver",
                        "Offer",
                        ride.OfferId,
                        ride.OfferStartLocationId,
                        ride.OfferStartCity,
                        ride.OfferStartAddress,
                        ride.OfferDestLocationId,
                        ride.OfferDestCity,
                        ride.OfferDestAddress,
                        ride.OfferPrice,
                        ride.OfferSeats,
                        ride.StartAt,
                        ride.OfferCreatedAt));
            }

            if (ride.IsPassenger && !ride.IsDriver)
            {
                deduped.TryAdd(
                    ("Need", ride.NeedId),
                    new FrequentRouteSample(
                        "Passenger",
                        "Need",
                        ride.NeedId,
                        ride.NeedStartLocationId,
                        ride.NeedStartCity,
                        ride.NeedStartAddress,
                        ride.NeedDestLocationId,
                        ride.NeedDestCity,
                        ride.NeedDestAddress,
                        ride.NeedPrice,
                        ride.NeedSeats,
                        ride.StartAt,
                        ride.NeedCreatedAt));
            }
        }

        return deduped.Values
            .Where(s => !string.IsNullOrWhiteSpace(s.OriginCity)
                        && !string.IsNullOrWhiteSpace(s.DestinationCity)
                        && !string.Equals(s.OriginCity.Trim(), s.DestinationCity.Trim(), StringComparison.OrdinalIgnoreCase))
            .GroupBy(s => (
                OriginCity: s.OriginCity.Trim().ToLowerInvariant(),
                DestCity: s.DestinationCity.Trim().ToLowerInvariant(),
                s.Role))
            .Select(g =>
            {
                var ordered = g
                    .OrderByDescending(x => x.StartAt)
                    .ThenByDescending(x => x.CreatedAt)
                    .ThenByDescending(x => x.SourceAdId)
                    .ToList();
                var latest = ordered[0];
                var typicalPrice = ordered
                    .Select(x => x.Price)
                    .OrderBy(p => p)
                    .ElementAt(ordered.Count / 2);
                var typicalSeats = ordered
                    .Select(x => x.Seats)
                    .OrderBy(c => c)
                    .ElementAt(ordered.Count / 2);

                return new FrequentRouteModel
                {
                    OriginLocationId = latest.OriginLocationId,
                    OriginCity = latest.OriginCity.Trim(),
                    OriginAddress = latest.OriginAddress,
                    DestinationLocationId = latest.DestinationLocationId,
                    DestinationCity = latest.DestinationCity.Trim(),
                    DestinationAddress = latest.DestinationAddress,
                    Role = latest.Role,
                    SourceAdType = latest.SourceAdType,
                    SourceAdId = latest.SourceAdId,
                    TypicalPrice = typicalPrice,
                    TypicalSeats = typicalSeats,
                    TripCount = ordered.Count,
                    LastTraveledAt = latest.StartAt
                };
            })
            .OrderByDescending(r => r.TripCount)
            .ThenByDescending(r => r.LastTraveledAt)
            .ThenByDescending(r => r.SourceAdId)
            .Take(maxCount)
            .ToList();
    }

    public Task<int> GetNoShowCountForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.NoShow
                        && t.NoShowReportedByUserId != null
                        && t.NoShowReportedByUserId != userId
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && !t.Reports!.Any(r =>
                            !r.IsDeleted
                            && r.Category == EReportCategory.NoShow
                            && r.Status == EReportStatus.Open
                            && r.DisputedAt != null))
            .CountAsync(cancellationToken);
    }

    public Task<int> GetConfirmedNoShowCountInWindowAsync(
        Guid userId,
        DateTime windowStartUtc,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.NoShow
                        && t.NoShowReportedByUserId != null
                        && t.NoShowReportedByUserId != userId
                        && t.NoShowReportedAt != null
                        && t.NoShowReportedAt.Value >= windowStartUtc
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && !t.Reports!.Any(r =>
                            !r.IsDeleted
                            && r.Category == EReportCategory.NoShow
                            && r.Status == EReportStatus.Open
                            && r.DisputedAt != null))
            .CountAsync(cancellationToken);
    }

    public Task<int> GetLateCancellationCountInWindowAsync(
        Guid userId,
        DateTime windowStartUtc,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Cancelled
                        && t.IsLateCancellation
                        && t.CancelledByUserId == userId
                        && t.CancelledAt != null
                        && t.CancelledAt.Value >= windowStartUtc)
            .CountAsync(cancellationToken);
    }

    public async Task<bool> TryRestoreCompletedFromNoShowAsync(
        Transport transport,
        DateTime restoredAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsRelational())
        {
            if (transport.IsDeleted || transport.Status != ETransportStatus.NoShow)
            {
                return false;
            }

            transport.RestoreCompletedFromNoShow();
            await DbContext.SaveChangesAsync(cancellationToken);
            return true;
        }

        var updated = await DbSet
            .Where(t => t.Id == transport.Id && !t.IsDeleted && t.Status == ETransportStatus.NoShow)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.Status, ETransportStatus.Completed)
                    .SetProperty(t => t.NoShowReportedByUserId, (Guid?)null)
                    .SetProperty(t => t.NoShowReportedAt, (DateTime?)null)
                    .SetProperty(t => t.NoShowReason, (string?)null)
                    .SetProperty(t => t.ModifiedAt, restoredAtUtc),
                cancellationToken);
        if (updated == 1)
        {
            _mutationState?.RecordWrite();
        }

        return updated == 1;
    }

    public async Task<bool> TryUpdateCheckInAsync(
        Transport transport,
        bool isDriver,
        RideCheckIn checkIn,
        DateTime modifiedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (!DbContext.Database.IsRelational())
        {
            if (transport.IsDeleted || transport.Status != ETransportStatus.Accepted)
            {
                return false;
            }

            if (isDriver)
            {
                transport.RecordDriverCheckIn(checkIn);
            }
            else
            {
                transport.RecordPassengerCheckIn(checkIn);
            }

            await DbContext.SaveChangesAsync(cancellationToken);
            return true;
        }

        var updated = isDriver
            ? await DbSet
                .Where(t => t.Id == transport.Id && !t.IsDeleted && t.Status == ETransportStatus.Accepted)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.DriverCheckInStatus, checkIn.Status)
                        .SetProperty(t => t.DriverCheckInDelayMinutes, checkIn.DelayMinutes)
                        .SetProperty(t => t.DriverCheckInUpdatedAtUtc, checkIn.UpdatedAtUtc)
                        .SetProperty(t => t.ModifiedAt, modifiedAtUtc),
                    cancellationToken)
            : await DbSet
                .Where(t => t.Id == transport.Id && !t.IsDeleted && t.Status == ETransportStatus.Accepted)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.PassengerCheckInStatus, checkIn.Status)
                        .SetProperty(t => t.PassengerCheckInDelayMinutes, checkIn.DelayMinutes)
                        .SetProperty(t => t.PassengerCheckInUpdatedAtUtc, checkIn.UpdatedAtUtc)
                        .SetProperty(t => t.ModifiedAt, modifiedAtUtc),
                    cancellationToken);

        if (updated == 1)
        {
            _mutationState?.RecordWrite();
        }

        return updated == 1;
    }

    public async Task<UserReliabilityMetrics> GetReliabilityMetricsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return UserReliabilityMetrics.Empty;
        }

        var metricsByUser = await UserReliabilityQueryHelper.GetMetricsForUsersAsync(
            DbContext,
            [userId],
            _timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);

        return metricsByUser.TryGetValue(userId, out var metrics)
            ? metrics
            : UserReliabilityMetrics.Empty;
    }

    public Task<int> GetActiveUpcomingMatchCountForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId)
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > utcNow)
            .CountAsync(cancellationToken);
    }

    public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOfferAsync(
        Guid offerId,
        CancellationToken cancellationToken = default) =>
        GetActiveMatchInfosForOffersAsync([offerId], cancellationToken);

    public async Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForOffersAsync(
        IReadOnlyCollection<Guid> offerIds,
        CancellationToken cancellationToken = default)
    {
        if (offerIds.Count == 0)
        {
            return [];
        }

        return await ProjectActiveMatchCascadeInfo(
                ActiveMatchesReadOnlyQuery().Where(t => offerIds.Contains(t.TransportOfferId)))
            .ToListAsync(cancellationToken);
    }

    public Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedAsync(
        Guid needId,
        CancellationToken cancellationToken = default) =>
        GetActiveMatchInfosForNeedsAsync([needId], cancellationToken);

    public async Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForNeedsAsync(
        IReadOnlyCollection<Guid> needIds,
        CancellationToken cancellationToken = default)
    {
        if (needIds.Count == 0)
        {
            return [];
        }

        return await ProjectActiveMatchCascadeInfo(
                ActiveMatchesReadOnlyQuery().Where(t => needIds.Contains(t.TransportNeedId)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetUpcomingActiveMatchInfosForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return await ProjectActiveMatchCascadeInfo(
                ActiveMatchesReadOnlyQuery().Where(t =>
                    (t.TransportNeed!.UserId == userId || t.TransportOffer!.UserId == userId)
                    && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > utcNow))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetActiveMatchInfosForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return await ProjectActiveMatchCascadeInfo(
                ActiveMatchesReadOnlyQuery().Where(t =>
                    t.TransportNeed!.UserId == userId || t.TransportOffer!.UserId == userId))
            .ToListAsync(cancellationToken);
    }

    public Task<bool> HasHistoricalOrPastAcceptedMatchForOfferAsync(
        Guid offerId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return HistoricalOrPastAcceptedMatchesQuery(utcNow)
            .AnyAsync(t => t.TransportOfferId == offerId, cancellationToken);
    }

    public Task<bool> HasHistoricalOrPastAcceptedMatchForOffersAsync(
        IReadOnlyCollection<Guid> offerIds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        if (offerIds.Count == 0)
        {
            return Task.FromResult(false);
        }

        return HistoricalOrPastAcceptedMatchesQuery(utcNow)
            .AnyAsync(t => offerIds.Contains(t.TransportOfferId), cancellationToken);
    }

    public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedAsync(
        Guid needId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return HistoricalOrPastAcceptedMatchesQuery(utcNow)
            .AnyAsync(t => t.TransportNeedId == needId, cancellationToken);
    }

    public Task<bool> HasHistoricalOrPastAcceptedMatchForNeedsAsync(
        IReadOnlyCollection<Guid> needIds,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        if (needIds.Count == 0)
        {
            return Task.FromResult(false);
        }

        return HistoricalOrPastAcceptedMatchesQuery(utcNow)
            .AnyAsync(t => needIds.Contains(t.TransportNeedId), cancellationToken);
    }

    public async Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForOfferAsync(
        Guid offerId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return await ProjectActiveMatchCascadeInfo(
                CancellableMatchesReadOnlyQuery(utcNow).Where(t => t.TransportOfferId == offerId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetCancellableMatchInfosForNeedAsync(
        Guid needId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return await ProjectActiveMatchCascadeInfo(
                CancellableMatchesReadOnlyQuery(utcNow).Where(t => t.TransportNeedId == needId))
            .ToListAsync(cancellationToken);
    }

    private sealed class CancelTargetRow
    {
        public Guid Id { get; init; }
        public int Status { get; init; }
    }

    public Task<IReadOnlySet<Guid>> CancelMatchesAsync(
        IReadOnlyCollection<Guid> transportIds,
        IReadOnlyCollection<ETransportStatus> allowedStatuses,
        string cancellationReason,
        CancellationToken cancellationToken = default) =>
        CancelMatchesAsync(
            transportIds,
            allowedStatuses,
            cancellationReason,
            cancelledByUserId: null,
            cancelledAtUtc: null,
            lateCancellationTransportIds: null,
            cancellationToken);

    public async Task<IReadOnlySet<Guid>> CancelMatchesAsync(
        IReadOnlyCollection<Guid> transportIds,
        IReadOnlyCollection<ETransportStatus> allowedStatuses,
        string cancellationReason,
        Guid? cancelledByUserId,
        DateTime? cancelledAtUtc,
        IReadOnlyCollection<Guid>? lateCancellationTransportIds = null,
        CancellationToken cancellationToken = default)
    {
        if (cancelledByUserId.HasValue && cancelledByUserId.Value == Guid.Empty)
        {
            throw new ArgumentException("CancelledByUserId cannot be empty.", nameof(cancelledByUserId));
        }

        if (cancelledByUserId.HasValue != cancelledAtUtc.HasValue)
        {
            throw new ArgumentException("CancelledByUserId and CancelledAtUtc must both be provided or both be null.");
        }

        var uniqueIds = transportIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();
        var statusList = allowedStatuses
            .Distinct()
            .ToArray();
        if (uniqueIds.Length == 0 || statusList.Length == 0)
        {
            return new HashSet<Guid>();
        }

        var normalizedCancelledAtUtc = cancelledAtUtc.HasValue
            ? DateTime.SpecifyKind(cancelledAtUtc.Value, DateTimeKind.Utc)
            : (DateTime?)null;
        var lateIds = cancelledByUserId.HasValue && lateCancellationTransportIds != null
            ? lateCancellationTransportIds.Where(id => id != Guid.Empty).ToHashSet()
            : new HashSet<Guid>();

        if (!DbContext.Database.IsRelational())
        {
            var entities = await Queryable
                .Where(t => uniqueIds.Contains(t.Id) && statusList.Contains(t.Status))
                .ToListAsync(cancellationToken);

            var cancelledIds = new HashSet<Guid>(entities.Count);
            foreach (var entity in entities)
            {
                var isLate = entity.Status == ETransportStatus.Accepted && lateIds.Contains(entity.Id);
                entity.Cancel(cancellationReason, cancelledByUserId, normalizedCancelledAtUtc, isLate);
                cancelledIds.Add(entity.Id);
            }

            if (cancelledIds.Count > 0)
            {
                await DbContext.SaveChangesAsync(cancellationToken);
            }

            return cancelledIds;
        }

        List<(Guid Id, ETransportStatus Status)> targetRows;
        if (DbContext.Database.IsNpgsql())
        {
            var statusInts = statusList.Select(s => (int)s).ToArray();
            var rows = await DbContext.Database
                .SqlQuery<CancelTargetRow>(
                    $"""
                    SELECT "Id", "Status"
                    FROM "Transports"
                    WHERE "Id" = ANY({uniqueIds})
                      AND NOT "IsDeleted"
                      AND "Status" = ANY({statusInts})
                    ORDER BY "Id"
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
            targetRows = rows.Select(r => (r.Id, (ETransportStatus)r.Status)).ToList();
        }
        else
        {
            var rows = await DbSet
                .Where(t => uniqueIds.Contains(t.Id) && !t.IsDeleted && statusList.Contains(t.Status))
                .OrderBy(t => t.Id)
                .Select(t => new { t.Id, t.Status })
                .ToListAsync(cancellationToken);
            targetRows = rows.Select(r => (r.Id, r.Status)).ToList();
        }

        if (targetRows.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var modifiedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var lateAcceptedIds = targetRows
            .Where(r => r.Status == ETransportStatus.Accepted && lateIds.Contains(r.Id))
            .Select(r => r.Id)
            .ToArray();
        var nonLateAcceptedIds = targetRows
            .Where(r => r.Status == ETransportStatus.Accepted && !lateIds.Contains(r.Id))
            .Select(r => r.Id)
            .ToArray();
        var nonAcceptedIds = targetRows
            .Where(r => r.Status != ETransportStatus.Accepted)
            .Select(r => r.Id)
            .ToArray();

        var totalUpdated = 0;

        if (lateAcceptedIds.Length > 0)
        {
            totalUpdated += await DbSet
                .Where(t => lateAcceptedIds.Contains(t.Id) && !t.IsDeleted && statusList.Contains(t.Status))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.Status, ETransportStatus.Cancelled)
                        .SetProperty(t => t.WasAccepted, true)
                        .SetProperty(t => t.CancellationReason, cancellationReason)
                        .SetProperty(t => t.CancelledByUserId, cancelledByUserId)
                        .SetProperty(t => t.CancelledAt, normalizedCancelledAtUtc)
                        .SetProperty(t => t.IsLateCancellation, true)
                        .SetProperty(t => t.ModifiedAt, modifiedAtUtc),
                    cancellationToken);
        }

        if (nonLateAcceptedIds.Length > 0)
        {
            totalUpdated += await DbSet
                .Where(t => nonLateAcceptedIds.Contains(t.Id) && !t.IsDeleted && statusList.Contains(t.Status))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.Status, ETransportStatus.Cancelled)
                        .SetProperty(t => t.WasAccepted, true)
                        .SetProperty(t => t.CancellationReason, cancellationReason)
                        .SetProperty(t => t.CancelledByUserId, cancelledByUserId)
                        .SetProperty(t => t.CancelledAt, normalizedCancelledAtUtc)
                        .SetProperty(t => t.IsLateCancellation, false)
                        .SetProperty(t => t.ModifiedAt, modifiedAtUtc),
                    cancellationToken);
        }

        if (nonAcceptedIds.Length > 0)
        {
            totalUpdated += await DbSet
                .Where(t => nonAcceptedIds.Contains(t.Id) && !t.IsDeleted && statusList.Contains(t.Status))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.Status, ETransportStatus.Cancelled)
                        .SetProperty(t => t.WasAccepted, false)
                        .SetProperty(t => t.CancellationReason, cancellationReason)
                        .SetProperty(t => t.CancelledByUserId, cancelledByUserId)
                        .SetProperty(t => t.CancelledAt, normalizedCancelledAtUtc)
                        .SetProperty(t => t.IsLateCancellation, false)
                        .SetProperty(t => t.ModifiedAt, modifiedAtUtc),
                    cancellationToken);
        }

        if (totalUpdated > 0)
        {
            _mutationState?.RecordWrite();
        }

        return targetRows.Select(r => r.Id).ToHashSet();
    }

    public async Task<IReadOnlyList<ActiveMatchCascadeInfo>> GetSubmittedMatchInfosBetweenUsersAsync(
        Guid userAId,
        Guid userBId,
        CancellationToken cancellationToken = default)
    {
        return await ProjectActiveMatchCascadeInfo(
                ReadOnlyQueryable.Where(t =>
                    t.Status == ETransportStatus.Submitted
                    && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                    && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                    && ((t.TransportNeed.UserId == userAId && t.TransportOffer.UserId == userBId)
                        || (t.TransportNeed.UserId == userBId && t.TransportOffer.UserId == userAId))))
            .ToListAsync(cancellationToken);
    }

    public Task<bool> HasUpcomingAcceptedMatchBetweenUsersAsync(
        Guid userAId,
        Guid userBId,
        DateTime utcNow,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(t =>
                t.Status == ETransportStatus.Accepted
                && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                && ((t.TransportNeed.UserId == userAId && t.TransportOffer.UserId == userBId)
                    || (t.TransportNeed.UserId == userBId && t.TransportOffer.UserId == userAId))
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > utcNow,
                cancellationToken);
    }

    private IQueryable<Transport> ActiveMatchesReadOnlyQuery()
    {
        return ReadOnlyQueryable
            .Where(t => (t.Status == ETransportStatus.Submitted || t.Status == ETransportStatus.Accepted)
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted);
    }

    private IQueryable<Transport> CancellableMatchesReadOnlyQuery(DateTime utcNow)
    {
        return ActiveMatchesReadOnlyQuery()
            .Where(t => t.Status == ETransportStatus.Submitted
                        || (t.Status == ETransportStatus.Accepted
                            && (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > utcNow));
    }

    private IQueryable<Transport> HistoricalOrPastAcceptedMatchesQuery(DateTime utcNow)
    {
        return ReadOnlyQueryable
            .Where(t => t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.Status == ETransportStatus.Completed
                            || t.Status == ETransportStatus.NoShow
                            || (t.Status == ETransportStatus.Accepted
                                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow)));
    }

    private static IQueryable<ActiveMatchCascadeInfo> ProjectActiveMatchCascadeInfo(IQueryable<Transport> query)
    {
        return query.Select(t => new ActiveMatchCascadeInfo(
            t.Id,
            t.TransportNeedId,
            t.TransportOfferId,
            t.TransportNeed!.IsAd,
            t.TransportNeed.IsAd
                ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
            t.TransportNeed.IsAd
                ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
            new ActiveMatchParticipantInfo(
                t.TransportNeed.UserId,
                t.TransportNeed.User != null ? t.TransportNeed.User.Email : null,
                t.TransportNeed.User != null ? (t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName).Trim() : string.Empty,
                t.TransportNeed.User == null || t.TransportNeed.User.IsDeleted),
            new ActiveMatchParticipantInfo(
                t.TransportOffer!.UserId,
                t.TransportOffer.User != null ? t.TransportOffer.User.Email : null,
                t.TransportOffer.User != null ? (t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName).Trim() : string.Empty,
                t.TransportOffer.User == null || t.TransportOffer.User.IsDeleted),
            t.Status,
            t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt));
    }

    private static IQueryable<TransportMatchModel> ProjectMatches(
        IQueryable<Transport> query,
        Guid viewerUserId,
        DateTime utcNow,
        double decisionCutoffSeconds,
        bool projectPassengerAsSubmitter = false)
    {
        var noShowCutoff = utcNow.AddHours(-24);
        var disputeCutoff = utcNow.AddHours(-48);
        var reviewCutoff = utcNow.AddDays(-14);
        var confirmLatestStartAt = utcNow.Add(RideCheckIn.ConfirmationBeforeDepartureWindow);
        var checkInLatestStartAt = utcNow.Add(RideCheckIn.BeforeDepartureWindow);
        var checkInEarliestStartAt = utcNow.Subtract(RideCheckIn.AfterDepartureGraceWindow);
        var liveLocLatestStartAt = utcNow.Add(LiveDriverLocation.BeforeDepartureWindow);
        var liveLocEarliestStartAt = utcNow.Subtract(LiveDriverLocation.AfterDepartureGraceWindow);
        return query.Select(t => new TransportMatchModel
        {
            Id = t.Id,
            TransportNeedId = t.TransportNeedId,
            TransportOfferId = t.TransportOfferId,
            SubmitterUserId = projectPassengerAsSubmitter
                              && t.TransportOffer != null
                              && t.TransportOffer.UserId == t.UserId
                              && t.TransportNeed != null
                ? t.TransportNeed.UserId
                : t.UserId,
            Status = t.Status.ToString(),
            CreatedAt = t.CreatedAt,
            DecisionCutoffAtUtc = t.Status == ETransportStatus.Submitted
                                  && t.TransportNeed != null
                                  && t.TransportOffer != null
                ? (DateTime?)(t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt).AddSeconds(-decisionCutoffSeconds)
                : null,
            PersonCount = t.TransportNeed != null ? t.TransportNeed.PersonCount : 0,
            AvailableSeatCount = t.TransportOffer != null ? t.TransportOffer.AvailableSeatCount : 0,
            Price = t.TransportNeed != null && t.TransportNeed.IsAd
                ? (t.TransportOffer != null ? t.TransportOffer.Price : 0)
                : (t.TransportNeed != null ? t.TransportNeed.Price : 0),
            AcceptedPaymentMethods = PaymentMethodHelper.ToMethodNames(
                t.TransportOffer != null && t.TransportOffer.AcceptsCash,
                t.TransportOffer != null && t.TransportOffer.AcceptsBankTransfer),
            PaymentInstructions = t.TransportOffer != null
                                  && (t.TransportOffer.UserId == viewerUserId
                                      || t.Status == ETransportStatus.Accepted
                                      || t.Status == ETransportStatus.Completed)
                ? t.TransportOffer.PaymentInstructions
                : null,
            Description = t.TransportNeed != null && t.TransportNeed.IsAd
                ? (t.TransportOffer != null ? t.TransportOffer.Description : null)
                : (t.TransportNeed != null ? t.TransportNeed.Description : null),
            CancellationReason = t.CancellationReason,
            NoShowReason = t.NoShowReason,
            ContactUnlocked = t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed,
            Vehicle = t.TransportOffer != null && t.TransportOffer.Vehicle != null
                ? new MaskedVehicleModel
                {
                    Id = t.TransportOffer.Vehicle.Id,
                    Make = t.TransportOffer.Vehicle.Make,
                    Model = t.TransportOffer.Vehicle.Model,
                    Color = t.TransportOffer.Vehicle.Color,
                    DefaultSeatCount = t.TransportOffer.Vehicle.DefaultSeatCount,
                    Number = t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed
                        ? t.TransportOffer.Vehicle.Number
                        : null
                }
                : null,
            Submitter = projectPassengerAsSubmitter
                        && t.TransportOffer != null
                        && t.TransportOffer.UserId == t.UserId
                        && t.TransportNeed != null
                ? (t.TransportNeed.User != null
                    ? new PosterContactModel
                    {
                        FirstName = t.TransportNeed.User.FirstName,
                        LastName = t.TransportNeed.User.LastName,
                        AvatarUrl = t.TransportNeed.User.AvatarUrl,
                        Bio = t.TransportNeed.User.Bio,
                        Chattiness = TravelerProfileRules.FormatChattiness(t.TransportNeed.User.Chattiness),
                        MusicPreference = TravelerProfileRules.FormatMusicPreference(t.TransportNeed.User.MusicPreference),
                        SpokenLanguages = TravelerProfileRules.ParseSpokenLanguages(t.TransportNeed.User.SpokenLanguages),
                        Email = t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed
                            ? t.TransportNeed.User.Email
                            : null,
                        PhoneNumber = t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed
                            ? t.TransportNeed.User.PhoneNumber
                            : null,
                        ContactUnlocked = t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed,
                        EmailConfirmed = t.TransportNeed.User.EmailConfirmed,
                        ReviewCount = t.TransportNeed.User.ReviewsReceived!.Count(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)),
                        AverageRating = t.TransportNeed.User.ReviewsReceived!.Where(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)).Average(r => (double?)r.Rating)
                    }
                    : null)
                : (t.User != null
                    ? new PosterContactModel
                    {
                        FirstName = t.User.FirstName,
                        LastName = t.User.LastName,
                        AvatarUrl = t.User.AvatarUrl,
                        Bio = t.User.Bio,
                        Chattiness = TravelerProfileRules.FormatChattiness(t.User.Chattiness),
                        MusicPreference = TravelerProfileRules.FormatMusicPreference(t.User.MusicPreference),
                        SpokenLanguages = TravelerProfileRules.ParseSpokenLanguages(t.User.SpokenLanguages),
                        Email = t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed
                            ? t.User.Email
                            : null,
                        PhoneNumber = t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed
                            ? t.User.PhoneNumber
                            : null,
                        ContactUnlocked = t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed,
                        EmailConfirmed = t.User.EmailConfirmed,
                        ReviewCount = t.User.ReviewsReceived!.Count(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)),
                        AverageRating = t.User.ReviewsReceived!.Where(r => !r.IsDeleted && r.IsPublished && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)).Average(r => (double?)r.Rating)
                    }
                    : null),
            CanDecide = t.Status == ETransportStatus.Submitted
                && t.UserId != viewerUserId
                && (
                    (t.TransportNeed != null && t.TransportNeed.UserId == viewerUserId)
                    || (t.TransportOffer != null && t.TransportOffer.UserId == viewerUserId)
                ),
            CanCancel = (
                    t.Status == ETransportStatus.Submitted
                    || (t.Status == ETransportStatus.Accepted
                        && t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > utcNow)
                )
                && (
                    t.UserId == viewerUserId
                    || (t.TransportNeed != null && t.TransportNeed.UserId == viewerUserId)
                    || (t.TransportOffer != null && t.TransportOffer.UserId == viewerUserId)
                ),
            CanComplete = t.Status == ETransportStatus.Accepted
                && t.TransportNeed != null
                && t.TransportOffer != null
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow
                && (
                    t.UserId == viewerUserId
                    || t.TransportNeed.UserId == viewerUserId
                    || t.TransportOffer.UserId == viewerUserId
                ),
            CanReportNoShow = t.Status == ETransportStatus.Accepted
                && t.TransportNeed != null
                && t.TransportOffer != null
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= noShowCutoff
                && (
                    t.UserId == viewerUserId
                    || t.TransportNeed.UserId == viewerUserId
                    || t.TransportOffer.UserId == viewerUserId
                ),
            CanDisputeNoShow = t.Status == ETransportStatus.NoShow
                && t.NoShowReportedByUserId != null
                && t.NoShowReportedByUserId != viewerUserId
                && t.NoShowReportedAt != null
                && t.NoShowReportedAt.Value >= disputeCutoff
                && t.TransportNeed != null
                && t.TransportOffer != null
                && (
                    t.UserId == viewerUserId
                    || t.TransportNeed.UserId == viewerUserId
                    || t.TransportOffer.UserId == viewerUserId
                )
                && t.Reports!.Any(r =>
                    !r.IsDeleted
                    && r.Category == EReportCategory.NoShow
                    && r.Status == EReportStatus.Open
                    && r.DisputedAt == null),
            HasDisputedNoShow = t.Status == ETransportStatus.NoShow
                && t.Reports!.Any(r =>
                    !r.IsDeleted
                    && r.Category == EReportCategory.NoShow
                    && r.Status == EReportStatus.Open
                    && r.DisputedAt != null),
            HasReviewed = t.Reviews!.Any(r => !r.IsDeleted && r.ReviewerId == viewerUserId),
            CanReview = (t.Status == ETransportStatus.Accepted || t.Status == ETransportStatus.Completed)
                && t.TransportNeed != null
                && t.TransportOffer != null
                && t.TransportNeed.UserId != t.TransportOffer.UserId
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= utcNow
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= reviewCutoff
                && (
                    t.UserId == viewerUserId
                    || t.TransportNeed.UserId == viewerUserId
                    || t.TransportOffer.UserId == viewerUserId
                )
                && !t.Reviews!.Any(r => (!r.IsDeleted || r.IsModerated) && r.ReviewerId == viewerUserId),
            UnreadMessageCount = t.ChatMessages!.Count(m => !m.IsDeleted && m.SenderId != viewerUserId && m.ReadAt == null),
            CanConfirmAttendance = t.Status == ETransportStatus.Accepted
                && t.TransportNeed != null
                && !t.TransportNeed.IsDeleted
                && t.TransportOffer != null
                && !t.TransportOffer.IsDeleted
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= confirmLatestStartAt
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= checkInEarliestStartAt
                && (
                    t.UserId == viewerUserId
                    || t.TransportNeed.UserId == viewerUserId
                    || t.TransportOffer.UserId == viewerUserId
                ),
            CanCheckIn = t.Status == ETransportStatus.Accepted
                && t.TransportNeed != null
                && !t.TransportNeed.IsDeleted
                && t.TransportOffer != null
                && !t.TransportOffer.IsDeleted
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= checkInLatestStartAt
                && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= checkInEarliestStartAt
                && (
                    t.UserId == viewerUserId
                    || t.TransportNeed.UserId == viewerUserId
                    || t.TransportOffer.UserId == viewerUserId
                ),
            DriverCheckIn = new RideCheckInModel
            {
                Status = t.DriverCheckInStatus.ToString(),
                DelayMinutes = t.DriverCheckInDelayMinutes,
                UpdatedAtUtc = t.DriverCheckInUpdatedAtUtc
            },
            PassengerCheckIn = new RideCheckInModel
            {
                Status = t.PassengerCheckInStatus.ToString(),
                DelayMinutes = t.PassengerCheckInDelayMinutes,
                UpdatedAtUtc = t.PassengerCheckInUpdatedAtUtc
            },
            LiveLocation = t.Status == ETransportStatus.Accepted
                           && t.TransportNeed != null
                           && !t.TransportNeed.IsDeleted
                           && t.TransportOffer != null
                           && !t.TransportOffer.IsDeleted
                           && t.TransportOffer.User != null
                           && !t.TransportOffer.User.IsDeleted
                           && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= liveLocLatestStartAt
                           && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) >= liveLocEarliestStartAt
                           && (
                               t.UserId == viewerUserId
                               || t.TransportNeed.UserId == viewerUserId
                               || t.TransportOffer.UserId == viewerUserId
                           )
                           && t.TransportOffer.LiveLatitude != null
                           && t.TransportOffer.LiveLongitude != null
                           && t.TransportOffer.LiveLocationUpdatedAtUtc != null
                           && t.TransportOffer.LiveLocationExpiresAtUtc != null
                           && t.TransportOffer.LiveLocationExpiresAtUtc > utcNow
                ? new LiveLocationModel
                {
                    Latitude = t.TransportOffer.LiveLatitude.Value,
                    Longitude = t.TransportOffer.LiveLongitude.Value,
                    Heading = t.TransportOffer.LiveHeading,
                    UpdatedAtUtc = t.TransportOffer.LiveLocationUpdatedAtUtc.Value,
                    ExpiresAtUtc = t.TransportOffer.LiveLocationExpiresAtUtc.Value
                }
                : null
        });
    }

    private sealed record ResolvedSegmentMetadata(
        MatchedStopModel PickupStop,
        MatchedStopModel DropoffStop,
        DateTime? EstimatedPickupAt,
        decimal SegmentPrice,
        int LegRemainingSeatCount);

    private async Task PopulateMatchSegmentMetadataAsync(
        List<TransportMatchModel> items,
        Guid viewerUserId,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        var transportIds = items.Select(m => m.Id).Distinct().ToList();
        var unlockByTransportId = items.ToDictionary(
            m => m.Id,
            m => m.ContactUnlocked || m.Status is "Accepted" or "Completed" or "NoShow");

        var metadata = await LoadSegmentMetadataByTransportIdAsync(
            transportIds,
            viewerUserId,
            unlockByTransportId,
            cancellationToken);

        foreach (var item in items)
        {
            if (metadata.TryGetValue(item.Id, out var seg))
            {
                item.MatchedPickupStop = seg.PickupStop;
                item.MatchedDropoffStop = seg.DropoffStop;
                item.EstimatedPickupAt = seg.EstimatedPickupAt;
                item.SegmentPrice = seg.SegmentPrice;
                item.LegRemainingSeatCount = seg.LegRemainingSeatCount;
            }
        }
    }

    private async Task PopulateScheduleSegmentMetadataAsync(
        IReadOnlyList<ScheduleItemModel> items,
        Guid viewerUserId,
        CancellationToken cancellationToken)
    {
        var matchedOfferItems = items
            .Where(i => i.TargetAdType == "Offer" && i.Status != "Open")
            .ToList();
        if (matchedOfferItems.Count == 0)
        {
            return;
        }

        var transportIds = matchedOfferItems.Select(i => i.Id).Distinct().ToList();
        var unlockByTransportId = matchedOfferItems.ToDictionary(
            i => i.Id,
            i => i.Status is "Accepted" or "Completed" or "NoShow");

        var metadata = await LoadSegmentMetadataByTransportIdAsync(
            transportIds,
            viewerUserId,
            unlockByTransportId,
            cancellationToken);

        foreach (var item in matchedOfferItems)
        {
            if (metadata.TryGetValue(item.Id, out var seg))
            {
                item.MatchedPickupStop = seg.PickupStop;
                item.MatchedDropoffStop = seg.DropoffStop;
                item.EstimatedPickupAt = seg.EstimatedPickupAt;
                item.SegmentPrice = seg.SegmentPrice;
                item.LegRemainingSeatCount = seg.LegRemainingSeatCount;
            }
        }
    }

    internal sealed record SegmentMetadataOfferRow(
        Guid Id,
        decimal Price,
        int AvailableSeatCount,
        DateTime StartAt,
        string StartCity,
        string? StartAddress,
        double? StartLat,
        double? StartLng,
        string DestCity,
        string? DestAddress,
        double? DestLat,
        double? DestLng,
        List<RouteStopInfo> ActiveStops);

    internal IQueryable<SegmentMetadataOfferRow> BuildSegmentMetadataOfferQuery(IReadOnlyCollection<Guid> offerIds) =>
        ReadOnlyQueryableFor<TransportOffer>()
            .Where(o => offerIds.Contains(o.Id))
            .Select(o => new SegmentMetadataOfferRow(
                o.Id,
                o.Price,
                o.AvailableSeatCount,
                o.StartAt,
                o.StartLocation != null ? o.StartLocation.City : string.Empty,
                o.StartLocation != null ? o.StartLocation.Address : null,
                o.StartLocation != null && o.StartLocation.Coordinates != null ? (double?)o.StartLocation.Coordinates.Latitude : null,
                o.StartLocation != null && o.StartLocation.Coordinates != null ? (double?)o.StartLocation.Coordinates.Longitude : null,
                o.DestinationLocation != null ? o.DestinationLocation.City : string.Empty,
                o.DestinationLocation != null ? o.DestinationLocation.Address : null,
                o.DestinationLocation != null && o.DestinationLocation.Coordinates != null ? (double?)o.DestinationLocation.Coordinates.Latitude : null,
                o.DestinationLocation != null && o.DestinationLocation.Coordinates != null ? (double?)o.DestinationLocation.Coordinates.Longitude : null,
                o.StopLocations!
                    .Where(s => !s.IsDeleted)
                    .OrderBy(s => s.OrderIndex)
                    .Select(s => new RouteStopInfo(
                        s.Id,
                        s.OrderIndex,
                        s.City,
                        s.Address,
                        s.Coordinates != null ? (double?)s.Coordinates.Latitude : null,
                        s.Coordinates != null ? (double?)s.Coordinates.Longitude : null,
                        s.EstimatedOffsetMinutes,
                        s.PriceFromStart))
                    .ToList()));

    private async Task<Dictionary<Guid, ResolvedSegmentMetadata>> LoadSegmentMetadataByTransportIdAsync(
        List<Guid> transportIds,
        Guid viewerUserId,
        Dictionary<Guid, bool> contactUnlockedByTransportId,
        CancellationToken cancellationToken)
    {
        var transportRows = await ReadOnlyQueryable
            .Where(t => transportIds.Contains(t.Id)
                        && t.TransportNeed != null
                        && !t.TransportNeed.IsAd
                        && t.TransportOffer != null)
            .Select(t => new
            {
                t.Id,
                t.TransportOfferId,
                OfferOwnerUserId = t.TransportOffer!.UserId,
                t.PickupStopId,
                t.DropoffStopId,
                t.EstimatedPickupAt,
                PickupStop = t.PickupStop == null
                    ? null
                    : new RouteStopInfo(
                        t.PickupStop.Id,
                        t.PickupStop.OrderIndex,
                        t.PickupStop.City,
                        t.PickupStop.Address,
                        t.PickupStop.Coordinates != null ? (double?)t.PickupStop.Coordinates.Latitude : null,
                        t.PickupStop.Coordinates != null ? (double?)t.PickupStop.Coordinates.Longitude : null,
                        t.PickupStop.EstimatedOffsetMinutes,
                        t.PickupStop.PriceFromStart),
                DropoffStop = t.DropoffStop == null
                    ? null
                    : new RouteStopInfo(
                        t.DropoffStop.Id,
                        t.DropoffStop.OrderIndex,
                        t.DropoffStop.City,
                        t.DropoffStop.Address,
                        t.DropoffStop.Coordinates != null ? (double?)t.DropoffStop.Coordinates.Latitude : null,
                        t.DropoffStop.Coordinates != null ? (double?)t.DropoffStop.Coordinates.Longitude : null,
                        t.DropoffStop.EstimatedOffsetMinutes,
                        t.DropoffStop.PriceFromStart)
            })
            .ToListAsync(cancellationToken);

        if (transportRows.Count == 0)
        {
            return new Dictionary<Guid, ResolvedSegmentMetadata>();
        }

        var offerIds = transportRows.Select(r => r.TransportOfferId).Distinct().ToList();
        var offerRows = (await BuildSegmentMetadataOfferQuery(offerIds)
                .ToListAsync(cancellationToken))
            .ToDictionary(o => o.Id);

        var acceptedSegmentsByOfferId = (await ReadOnlyQueryable
                .Where(tr => offerIds.Contains(tr.TransportOfferId)
                             && tr.Status == ETransportStatus.Accepted
                             && tr.TransportNeed != null
                             && !tr.TransportNeed.IsDeleted)
                .Select(tr => new
                {
                    tr.TransportOfferId,
                    tr.PickupStopId,
                    tr.DropoffStopId,
                    tr.TransportNeed!.PersonCount
                })
                .ToListAsync(cancellationToken))
            .GroupBy(x => x.TransportOfferId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<BookedSegmentInfo>)g
                    .Select(x => new BookedSegmentInfo(x.PickupStopId, x.DropoffStopId, x.PersonCount))
                    .ToList());

        var result = new Dictionary<Guid, ResolvedSegmentMetadata>(transportRows.Count);
        foreach (var row in transportRows)
        {
            if (!offerRows.TryGetValue(row.TransportOfferId, out var offer))
            {
                continue;
            }

            var includeAddress = (contactUnlockedByTransportId.TryGetValue(row.Id, out var unlocked) && unlocked)
                                 || row.OfferOwnerUserId == viewerUserId;
            var start = new RouteEndpointInfo(offer.StartCity, offer.StartAddress, offer.StartLat, offer.StartLng);
            var dest = new RouteEndpointInfo(offer.DestCity, offer.DestAddress, offer.DestLat, offer.DestLng);

            var acceptedSegments = acceptedSegmentsByOfferId.TryGetValue(row.TransportOfferId, out var segs)
                ? segs
                : Array.Empty<BookedSegmentInfo>();

            var legRemaining = MultiStopRouteHelper.ComputeLegRemainingSeats(
                offer.AvailableSeatCount,
                offer.ActiveStops,
                acceptedSegments);

            var (boardIndex, alightIndex) = MultiStopRouteHelper.ResolvePersistedSegmentBounds(
                offer.ActiveStops,
                row.PickupStopId,
                row.DropoffStopId);

            var pickupModel = row.PickupStop != null
                ? new MatchedStopModel
                {
                    StopId = row.PickupStop.Id,
                    OrderIndex = row.PickupStop.OrderIndex,
                    City = row.PickupStop.City,
                    Address = includeAddress ? row.PickupStop.Address : null,
                    Latitude = row.PickupStop.Latitude,
                    Longitude = row.PickupStop.Longitude,
                    EstimatedOffsetMinutes = row.PickupStop.EstimatedOffsetMinutes,
                    IsRouteOrigin = false,
                    IsRouteDestination = false
                }
                : MultiStopRouteHelper.BuildMatchedStopModel(start, offer.ActiveStops, dest, 0, includeAddress);

            var dropoffModel = row.DropoffStop != null
                ? new MatchedStopModel
                {
                    StopId = row.DropoffStop.Id,
                    OrderIndex = row.DropoffStop.OrderIndex,
                    City = row.DropoffStop.City,
                    Address = includeAddress ? row.DropoffStop.Address : null,
                    Latitude = row.DropoffStop.Latitude,
                    Longitude = row.DropoffStop.Longitude,
                    EstimatedOffsetMinutes = row.DropoffStop.EstimatedOffsetMinutes,
                    IsRouteOrigin = false,
                    IsRouteDestination = false
                }
                : MultiStopRouteHelper.BuildMatchedStopModel(start, offer.ActiveStops, dest, offer.ActiveStops.Count + 1, includeAddress);

            var segmentPrice = MultiStopRouteHelper.ComputeSegmentPrice(
                offer.Price,
                start,
                offer.ActiveStops,
                dest,
                boardIndex,
                alightIndex);
            var legRemainingCount = MultiStopRouteHelper.GetSegmentRemainingSeats(legRemaining, boardIndex, alightIndex);
            var estimatedPickupAt = row.EstimatedPickupAt
                                    ?? (!row.PickupStopId.HasValue ? offer.StartAt : null);

            result[row.Id] = new ResolvedSegmentMetadata(
                pickupModel,
                dropoffModel,
                estimatedPickupAt,
                segmentPrice,
                legRemainingCount);
        }

        return result;
    }

    public async Task<ConversationsResponse> GetConversationsPagedAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        var baseQuery = ReadOnlyQueryable
            .Where(t => t.TransportNeed != null
                        && t.TransportOffer != null
                        && (t.TransportNeed.UserId == userId || t.TransportOffer.UserId == userId));

        var totalCount = await baseQuery.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new ConversationsResponse
            {
                Items = Array.Empty<ConversationSummaryModel>(),
                Page = normalizedPage,
                PageSize = normalizedPageSize,
                TotalCount = 0,
                TotalUnreadCount = 0
            };
        }

        var totalUnreadCount = await ReadOnlyQueryableFor<ChatMessage>()
            .Where(m => m.SenderId != userId
                        && m.ReadAt == null
                        && m.Transport != null
                        && !m.Transport.IsDeleted
                        && m.Transport.TransportNeed != null
                        && m.Transport.TransportOffer != null
                        && (m.Transport.TransportNeed.UserId == userId || m.Transport.TransportOffer.UserId == userId))
            .CountAsync(cancellationToken);

        if (skip >= totalCount)
        {
            return new ConversationsResponse
            {
                Items = Array.Empty<ConversationSummaryModel>(),
                Page = normalizedPage,
                PageSize = normalizedPageSize,
                TotalCount = totalCount,
                TotalUnreadCount = totalUnreadCount
            };
        }

        var items = await baseQuery
            .OrderByDescending(t => DbContext.ChatMessages
                .Where(m => !m.IsDeleted && m.TransportId == t.Id)
                .Max(m => (DateTime?)m.CreatedAt) ?? t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip(skip)
            .Take(normalizedPageSize)
            .Select(t => new ConversationSummaryModel
            {
                TransportId = t.Id,
                TargetAdId = t.TransportNeed!.IsAd ? t.TransportNeedId : t.TransportOfferId,
                TargetAdType = t.TransportNeed.IsAd ? "Need" : "Offer",
                Role = t.TransportNeed.UserId == userId ? "Passenger" : "Driver",
                MatchStatus = t.Status.ToString(),
                OriginCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                DestinationCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                StartAt = t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
                CounterpartUserId = t.TransportNeed.UserId == userId
                    ? t.TransportOffer!.UserId
                    : t.TransportNeed.UserId,
                CounterpartName = t.TransportNeed.UserId == userId
                    ? (t.TransportOffer!.User != null ? (t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName).Trim() : null)
                    : (t.TransportNeed.User != null ? (t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName).Trim() : null),
                LastMessagePreview = DbContext.ChatMessages
                    .Where(m => !m.IsDeleted && m.TransportId == t.Id)
                    .OrderByDescending(m => m.CreatedAt)
                    .ThenByDescending(m => m.Id)
                    .Select(m => m.Content)
                    .FirstOrDefault(),
                LastMessageAt = DbContext.ChatMessages
                    .Where(m => !m.IsDeleted && m.TransportId == t.Id)
                    .Max(m => (DateTime?)m.CreatedAt),
                LastMessageSenderId = DbContext.ChatMessages
                    .Where(m => !m.IsDeleted && m.TransportId == t.Id)
                    .OrderByDescending(m => m.CreatedAt)
                    .ThenByDescending(m => m.Id)
                    .Select(m => (Guid?)m.SenderId)
                    .FirstOrDefault(),
                LastActivityAt = DbContext.ChatMessages
                    .Where(m => !m.IsDeleted && m.TransportId == t.Id)
                    .Max(m => (DateTime?)m.CreatedAt) ?? t.CreatedAt,
                UnreadCount = DbContext.ChatMessages
                    .Count(m => !m.IsDeleted && m.TransportId == t.Id && m.SenderId != userId && m.ReadAt == null),
                IsReadOnly = t.Status == ETransportStatus.Denied
                    || t.Status == ETransportStatus.Cancelled
                    || t.Status == ETransportStatus.Expired
                    || t.Status == ETransportStatus.NoShow,
                IsBlocked = DbContext.UserBlocks.Any(b =>
                    !b.IsDeleted
                    && ((b.BlockerId == userId
                         && b.BlockedUserId == (t.TransportNeed.UserId == userId ? t.TransportOffer!.UserId : t.TransportNeed.UserId))
                        || (b.BlockedUserId == userId
                            && b.BlockerId == (t.TransportNeed.UserId == userId ? t.TransportOffer!.UserId : t.TransportNeed.UserId)))),
                MatchCreatedAt = t.CreatedAt
            })
            .ToListAsync(cancellationToken);

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.CounterpartName))
            {
                item.CounterpartName = null;
            }

            if (!string.IsNullOrEmpty(item.LastMessagePreview) && item.LastMessagePreview.Length > 120)
            {
                item.LastMessagePreview = $"{item.LastMessagePreview[..117]}...";
            }
        }

        return new ConversationsResponse
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount,
            TotalUnreadCount = totalUnreadCount
        };
    }

    public Task<OfferBroadcastInfo?> GetOfferBroadcastInfoAsync(
        Guid offerId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryableFor<TransportOffer>()
            .Where(o => o.Id == offerId)
            .Select(o => new OfferBroadcastInfo(o.Id, o.UserId))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OfferAcceptedMatchBroadcastTarget>> GetAcceptedMatchesForOfferBroadcastAsync(
        Guid offerId,
        CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(t => t.TransportOfferId == offerId
                        && t.Status == ETransportStatus.Accepted
                        && t.TransportNeed != null
                        && t.TransportOffer != null)
            .OrderBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .Select(t => new OfferAcceptedMatchBroadcastTarget(
                t.Id,
                t.TransportNeed!.UserId,
                t.TransportNeed.IsAd ? t.TransportNeedId : t.TransportOfferId,
                t.TransportNeed.IsAd))
            .ToListAsync(cancellationToken);
    }

    public async Task<TransportCalendarExportInfo?> GetCalendarExportInfoAsync(
        Guid transportId,
        CancellationToken cancellationToken = default)
    {
        var row = await ReadOnlyQueryable
            .Where(t => t.Id == transportId
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted)
            .Select(t => new
            {
                t.Id,
                t.Status,
                NeedUserId = t.TransportNeed!.UserId,
                OfferUserId = t.TransportOffer!.UserId,
                TargetAdId = t.TransportNeed.IsAd ? t.TransportNeedId : t.TransportOfferId,
                IsNeedAd = t.TransportNeed.IsAd,
                OriginCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                OriginAddress = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.Address : null)
                    : (t.TransportOffer.StartLocation != null ? t.TransportOffer.StartLocation.Address : null),
                OriginLatitude = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null && t.TransportNeed.StartLocation.Coordinates != null ? (double?)t.TransportNeed.StartLocation.Coordinates.Latitude : null)
                    : (t.TransportOffer.StartLocation != null && t.TransportOffer.StartLocation.Coordinates != null ? (double?)t.TransportOffer.StartLocation.Coordinates.Latitude : null),
                OriginLongitude = t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null && t.TransportNeed.StartLocation.Coordinates != null ? (double?)t.TransportNeed.StartLocation.Coordinates.Longitude : null)
                    : (t.TransportOffer.StartLocation != null && t.TransportOffer.StartLocation.Coordinates != null ? (double?)t.TransportOffer.StartLocation.Coordinates.Longitude : null),
                DestinationCity = t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                DestinationAddress = t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.Address : null)
                    : (t.TransportOffer.DestinationLocation != null ? t.TransportOffer.DestinationLocation.Address : null),
                DestinationLatitude = t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null && t.TransportNeed.DestinationLocation.Coordinates != null ? (double?)t.TransportNeed.DestinationLocation.Coordinates.Latitude : null)
                    : (t.TransportOffer.DestinationLocation != null && t.TransportOffer.DestinationLocation.Coordinates != null ? (double?)t.TransportOffer.DestinationLocation.Coordinates.Latitude : null),
                DestinationLongitude = t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null && t.TransportNeed.DestinationLocation.Coordinates != null ? (double?)t.TransportNeed.DestinationLocation.Coordinates.Longitude : null)
                    : (t.TransportOffer.DestinationLocation != null && t.TransportOffer.DestinationLocation.Coordinates != null ? (double?)t.TransportOffer.DestinationLocation.Coordinates.Longitude : null),
                StartAtUtc = t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
                PassengerFullName = t.TransportNeed.User != null
                    ? (t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName).Trim()
                    : string.Empty,
                DriverFullName = t.TransportOffer.User != null
                    ? (t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName).Trim()
                    : string.Empty,
                VehicleMake = t.TransportOffer.Vehicle != null ? t.TransportOffer.Vehicle.Make : null,
                VehicleModel = t.TransportOffer.Vehicle != null ? t.TransportOffer.Vehicle.Model : null,
                VehicleNumber = t.TransportOffer.Vehicle != null ? t.TransportOffer.Vehicle.Number : null,
                StopWaypoints = t.TransportOffer.StopLocations!
                    .Where(st => !st.IsDeleted && st.Coordinates != null)
                    .OrderBy(st => st.OrderIndex)
                    .Select(st => new { Lat = st.Coordinates!.Latitude, Lng = st.Coordinates!.Longitude })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (row == null)
        {
            return null;
        }

        var vehicleParts = new[] { row.VehicleMake, row.VehicleModel }
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!.Trim())
            .ToArray();
        var vehicleTitle = string.Join(" ", vehicleParts);
        var vehicleSummary = string.IsNullOrWhiteSpace(vehicleTitle)
            ? (string.IsNullOrWhiteSpace(row.VehicleNumber) ? null : row.VehicleNumber.Trim())
            : (string.IsNullOrWhiteSpace(row.VehicleNumber) ? vehicleTitle : $"{vehicleTitle} ({row.VehicleNumber.Trim()})");

        return new TransportCalendarExportInfo(
            row.Id,
            row.Status,
            row.NeedUserId,
            row.OfferUserId,
            row.TargetAdId,
            row.IsNeedAd,
            row.OriginCity,
            row.OriginAddress,
            row.OriginLatitude,
            row.OriginLongitude,
            row.DestinationCity,
            row.DestinationAddress,
            row.DestinationLatitude,
            row.DestinationLongitude,
            row.StartAtUtc,
            row.PassengerFullName,
            row.DriverFullName,
            vehicleSummary,
            row.IsNeedAd ? [] : row.StopWaypoints.Select(w => (w.Lat, w.Lng)).ToArray());
    }

    public Task<TransportShareAccessInfo?> GetShareAccessInfoAsync(
        Guid transportId,
        CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .Where(t => t.Id == transportId
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted)
            .Select(t => new TransportShareAccessInfo(
                t.Id,
                t.Status,
                t.TransportNeed!.UserId,
                t.TransportOffer!.UserId,
                t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<DueDepartureReminderCandidate>> GetAcceptedRidesForDepartureRemindersAsync(
        DateTime minStartAtUtc,
        DateTime maxStartAtUtc,
        int batchSize,
        DateTime? afterStartAtUtc = null,
        Guid? afterTransportId = null,
        CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
        {
            return Array.Empty<DueDepartureReminderCandidate>();
        }

        if (afterTransportId.HasValue && !afterStartAtUtc.HasValue)
        {
            throw new ArgumentException("afterStartAtUtc is required when afterTransportId is specified.", nameof(afterStartAtUtc));
        }

        var minUtc = DateTime.SpecifyKind(minStartAtUtc, DateTimeKind.Utc);
        var maxUtc = DateTime.SpecifyKind(maxStartAtUtc, DateTimeKind.Utc);
        var nowOffset = _timeProvider.GetUtcNow();

        var query = ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Accepted
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > minUtc
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= maxUtc);

        if (afterStartAtUtc.HasValue)
        {
            var cursorStartAtUtc = DateTime.SpecifyKind(afterStartAtUtc.Value, DateTimeKind.Utc);
            if (afterTransportId.HasValue)
            {
                var cursorTransportId = afterTransportId.Value;
                query = query.Where(t =>
                    (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > cursorStartAtUtc
                    || ((t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) == cursorStartAtUtc
                        && t.Id.CompareTo(cursorTransportId) > 0));
            }
            else
            {
                query = query.Where(t =>
                    (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > cursorStartAtUtc);
            }
        }

        return await query
            .OrderBy(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
            .ThenBy(t => t.Id)
            .Take(batchSize)
            .Select(t => new DueDepartureReminderCandidate(
                t.Id,
                t.TransportNeed!.IsAd ? t.TransportNeedId : t.TransportOfferId,
                t.TransportNeed.IsAd,
                t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                t.TransportNeed.UserId,
                t.TransportNeed.User != null ? t.TransportNeed.User.Email : null,
                t.TransportNeed.User != null ? (t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName).Trim() : string.Empty,
                t.TransportNeed.User != null ? t.TransportNeed.User.PreferredLocale : null,
                t.TransportNeed.User != null ? t.TransportNeed.User.DepartureReminderMinutes : null,
                t.TransportNeed.User != null
                    && !t.TransportNeed.User.IsDeleted
                    && (t.TransportNeed.User.LockoutEnd == null || t.TransportNeed.User.LockoutEnd <= nowOffset),
                t.TransportOffer!.UserId,
                t.TransportOffer.User != null ? t.TransportOffer.User.Email : null,
                t.TransportOffer.User != null ? (t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName).Trim() : string.Empty,
                t.TransportOffer.User != null ? t.TransportOffer.User.PreferredLocale : null,
                t.TransportOffer.User != null ? t.TransportOffer.User.DepartureReminderMinutes : null,
                t.TransportOffer.User != null
                    && !t.TransportOffer.User.IsDeleted
                    && (t.TransportOffer.User.LockoutEnd == null || t.TransportOffer.User.LockoutEnd <= nowOffset)))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PendingMatchTriageCandidate>> GetPendingMatchesForTriageRemindersAsync(
        DateTime minStartAtUtc,
        DateTime maxStartAtUtc,
        int batchSize,
        DateTime? afterStartAtUtc = null,
        Guid? afterTransportId = null,
        CancellationToken cancellationToken = default)
    {
        if (batchSize <= 0)
        {
            return Array.Empty<PendingMatchTriageCandidate>();
        }

        if (afterTransportId.HasValue && !afterStartAtUtc.HasValue)
        {
            throw new ArgumentException("afterStartAtUtc is required when afterTransportId is specified.", nameof(afterStartAtUtc));
        }

        var minUtc = DateTime.SpecifyKind(minStartAtUtc, DateTimeKind.Utc);
        var maxUtc = DateTime.SpecifyKind(maxStartAtUtc, DateTimeKind.Utc);
        var nowOffset = _timeProvider.GetUtcNow();

        var query = ReadOnlyQueryable
            .Where(t => t.Status == ETransportStatus.Submitted
                        && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                        && t.UserId != (t.TransportNeed.IsAd ? t.TransportNeed.UserId : t.TransportOffer.UserId)
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) > minUtc
                        && (t.TransportOffer.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt) <= maxUtc);

        if (afterStartAtUtc.HasValue)
        {
            var cursorStartAtUtc = DateTime.SpecifyKind(afterStartAtUtc.Value, DateTimeKind.Utc);
            if (afterTransportId.HasValue)
            {
                var cursorTransportId = afterTransportId.Value;
                query = query.Where(t =>
                    (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > cursorStartAtUtc
                    || ((t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) == cursorStartAtUtc
                        && t.Id.CompareTo(cursorTransportId) > 0));
            }
            else
            {
                query = query.Where(t =>
                    (t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt) > cursorStartAtUtc);
            }
        }

        return await query
            .OrderBy(t => t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed!.StartAt)
            .ThenBy(t => t.Id)
            .Take(batchSize)
            .Select(t => new PendingMatchTriageCandidate(
                t.Id,
                t.TransportNeed!.IsAd ? t.TransportNeedId : t.TransportOfferId,
                t.TransportNeed.IsAd,
                t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt,
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.StartLocation != null ? t.TransportNeed.StartLocation.City : string.Empty)
                    : (t.TransportOffer!.StartLocation != null ? t.TransportOffer.StartLocation.City : string.Empty),
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.DestinationLocation != null ? t.TransportNeed.DestinationLocation.City : string.Empty)
                    : (t.TransportOffer!.DestinationLocation != null ? t.TransportOffer.DestinationLocation.City : string.Empty),
                t.TransportNeed.IsAd ? t.TransportNeed.UserId : t.TransportOffer!.UserId,
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.User != null ? t.TransportNeed.User.Email : null)
                    : (t.TransportOffer!.User != null ? t.TransportOffer.User.Email : null),
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.User != null ? (t.TransportNeed.User.FirstName + " " + t.TransportNeed.User.LastName).Trim() : string.Empty)
                    : (t.TransportOffer!.User != null ? (t.TransportOffer.User.FirstName + " " + t.TransportOffer.User.LastName).Trim() : string.Empty),
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.User != null ? t.TransportNeed.User.PreferredLocale : null)
                    : (t.TransportOffer!.User != null ? t.TransportOffer.User.PreferredLocale : null),
                t.TransportNeed.IsAd
                    ? (t.TransportNeed.User != null
                        && !t.TransportNeed.User.IsDeleted
                        && (t.TransportNeed.User.LockoutEnd == null || t.TransportNeed.User.LockoutEnd <= nowOffset))
                    : (t.TransportOffer!.User != null
                        && !t.TransportOffer.User.IsDeleted
                        && (t.TransportOffer.User.LockoutEnd == null || t.TransportOffer.User.LockoutEnd <= nowOffset))))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AcceptedOfferMatchInfo>> GetAcceptedOfferMatchesAsync(
        Guid offerId,
        CancellationToken cancellationToken = default)
    {
        return await ReadOnlyQueryable
            .Where(t => t.TransportOfferId == offerId
                        && t.Status == ETransportStatus.Accepted
                        && t.TransportNeed != null
                        && !t.TransportNeed.IsDeleted
                        && t.TransportOffer != null
                        && !t.TransportOffer.IsDeleted)
            .Select(t => new AcceptedOfferMatchInfo(
                t.Id,
                t.TransportNeed!.UserId,
                t.TransportOffer!.IsAd ? t.TransportOffer.StartAt : t.TransportNeed.StartAt))
            .ToListAsync(cancellationToken);
    }

    private void ResolveMatchSubmitterAvatarUrls(IEnumerable<TransportMatchModel> items)
    {
        if (_fileStorageService == null)
        {
            return;
        }

        foreach (var item in items)
        {
            if (item.Submitter != null)
            {
                item.Submitter.AvatarUrl = _fileStorageService.ResolvePublicUrl(item.Submitter.AvatarUrl);
            }
        }
    }
}