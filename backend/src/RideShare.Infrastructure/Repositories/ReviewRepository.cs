using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Review;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class ReviewRepository : BaseRepository<Review>, IReviewRepository
{
    public ReviewRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default)
    {
        return ReadOnlyQueryable
            .AnyAsync(r => r.ReviewerId == reviewerId && r.TransportId == transportId, cancellationToken);
    }

    public async Task<(bool HasActiveReview, bool HasModeratedReview)> GetSubmissionBlockStateAsync(
        Guid reviewerId,
        Guid transportId,
        CancellationToken cancellationToken = default)
    {
        var flags = await DbSet
            .AsNoTracking()
            .Where(r => r.ReviewerId == reviewerId
                        && r.TransportId == transportId
                        && (!r.IsDeleted || r.IsModerated))
            .Select(r => new { r.IsDeleted, r.IsModerated })
            .ToListAsync(cancellationToken);

        return (
            HasActiveReview: flags.Any(f => !f.IsDeleted),
            HasModeratedReview: flags.Any(f => f.IsModerated));
    }

    public Task<Review?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public Task<Review?> GetCounterpartReviewForTransportAsync(
        Guid transportId,
        Guid actingReviewerId,
        CancellationToken cancellationToken = default)
    {
        return Queryable.FirstOrDefaultAsync(
            r => r.TransportId == transportId && r.ReviewerId != actingReviewerId,
            cancellationToken);
    }

    public async Task<int> PublishExpiredWindowReviewsAsync(
        DateTime windowCutoffUtc,
        DateTime publishedAtUtc,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        var candidateIds = await ReadOnlyQueryable
            .Where(r => !r.IsPublished
                        && r.Transport != null
                        && !r.Transport.IsDeleted
                        && r.Transport.Status != ETransportStatus.NoShow
                        && r.Transport.TransportNeed != null
                        && r.Transport.TransportOffer != null
                        && (r.Transport.TransportNeed.IsAd
                            ? r.Transport.TransportNeed.StartAt
                            : r.Transport.TransportOffer.StartAt) < windowCutoffUtc)
            .OrderBy(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .Select(r => r.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        if (candidateIds.Count == 0)
        {
            return 0;
        }

        if (DbContext.Database.IsRelational())
        {
            return await DbSet
                .Where(r => candidateIds.Contains(r.Id)
                            && !r.IsDeleted
                            && !r.IsPublished
                            && r.Transport != null
                            && !r.Transport.IsDeleted
                            && r.Transport.Status != ETransportStatus.NoShow)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(r => r.IsPublished, true)
                        .SetProperty(r => r.PublishedAt, publishedAtUtc)
                        .SetProperty(r => r.ModifiedAt, publishedAtUtc),
                    cancellationToken);
        }

        var entities = await Queryable
            .Where(r => candidateIds.Contains(r.Id)
                        && !r.IsPublished
                        && r.Transport != null
                        && !r.Transport.IsDeleted
                        && r.Transport.Status != ETransportStatus.NoShow)
            .ToListAsync(cancellationToken);

        foreach (var entity in entities)
        {
            entity.Publish(publishedAtUtc);
        }

        if (entities.Count > 0)
        {
            await DbContext.SaveChangesAsync(cancellationToken);
        }

        return entities.Count;
    }

    public async Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(
        Guid transportId,
        CancellationToken cancellationToken = default)
    {
        var reviewerIds = await DbSet
            .AsNoTracking()
            .Where(r => r.TransportId == transportId && (!r.IsDeleted || r.IsModerated))
            .Select(r => r.ReviewerId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return reviewerIds.ToHashSet();
    }

    public Task<ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ProjectToModel(ReadOnlyQueryable.Where(r => r.Id == id), includeReviewerLastName: true)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<UserRatingSummaryModel> GetSummaryForUserAsync(
        Guid revieweeUserId,
        int page,
        int pageSize,
        bool includeReviewerLastName = false,
        ReviewRoleFilter? role = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);

        var emailConfirmed = await DbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == revieweeUserId && !u.IsDeleted)
            .Select(u => u.EmailConfirmed)
            .FirstOrDefaultAsync(cancellationToken);

        var stats = await GetRoleSplitRatingStatsForUserAsync(revieweeUserId, cancellationToken);
        var filteredCount = stats.GetReviewCountForRole(role);
        if (filteredCount == 0)
        {
            var emptySummary = new UserRatingSummaryModel
            {
                EmailConfirmed = emailConfirmed,
                RecentReviews = Array.Empty<ReviewModel>(),
                Page = normalizedPage,
                PageSize = normalizedPageSize,
                TotalCount = 0
            };
            UserRatingMapper.Apply(emptySummary, stats);
            return emptySummary;
        }

        var paged = await GetPagedForUserAsync(
            revieweeUserId,
            normalizedPage,
            normalizedPageSize,
            includeReviewerLastName,
            role,
            cancellationToken);

        var summary = new UserRatingSummaryModel
        {
            EmailConfirmed = emailConfirmed,
            RecentReviews = paged.Items,
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalCount = paged.TotalCount
        };
        UserRatingMapper.Apply(summary, stats);
        return summary;
    }

    public async Task<PagedResult<ReviewModel>> GetPagedForUserAsync(
        Guid revieweeUserId,
        int page,
        int pageSize,
        bool includeReviewerLastName = false,
        ReviewRoleFilter? role = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        var query = ApplyRoleFilter(
            ReadOnlyQueryable.Where(r =>
                r.RevieweeId == revieweeUserId
                && r.IsPublished
                && (r.Transport == null || r.Transport.Status != ETransportStatus.NoShow)),
            role);
        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<ReviewModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await ProjectToModel(
                query
                    .OrderByDescending(r => r.CreatedAt)
                    .ThenByDescending(r => r.Id)
                    .Skip(skip)
                    .Take(normalizedPageSize),
                includeReviewerLastName)
            .ToListAsync(cancellationToken);

        return new PagedResult<ReviewModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    internal static IQueryable<Review> ApplyRoleFilter(
        IQueryable<Review> query,
        ReviewRoleFilter? role) =>
        role switch
        {
            ReviewRoleFilter.Driver => query.Where(r =>
                r.Transport != null
                && r.Transport.TransportOffer != null
                && r.Transport.TransportOffer.UserId == r.RevieweeId),
            ReviewRoleFilter.Passenger => query.Where(r =>
                !(r.Transport != null
                  && r.Transport.TransportOffer != null
                  && r.Transport.TransportOffer.UserId == r.RevieweeId)
                && r.Transport != null
                && r.Transport.TransportNeed != null
                && r.Transport.TransportNeed.UserId == r.RevieweeId),
            _ => query
        };

    private static IQueryable<ReviewModel> ProjectToModel(
        IQueryable<Review> query,
        bool includeReviewerLastName = false) =>
        query.Select(r => new ReviewModel
        {
            Id = r.Id,
            TransportId = r.TransportId,
            ReviewerId = r.ReviewerId,
            ReviewerName = r.Reviewer != null
                ? (includeReviewerLastName
                    ? (r.Reviewer.FirstName + " " + r.Reviewer.LastName).Trim()
                    : r.Reviewer.FirstName.Trim())
                : string.Empty,
            RevieweeId = r.RevieweeId,
            RevieweeRole = r.Transport != null && r.Transport.TransportOffer != null && r.Transport.TransportOffer.UserId == r.RevieweeId
                ? "Driver"
                : r.Transport != null && r.Transport.TransportNeed != null && r.Transport.TransportNeed.UserId == r.RevieweeId
                    ? "Passenger"
                    : null,
            OriginCity = r.Transport != null && r.Transport.TransportNeed != null
                ? (r.Transport.TransportNeed.IsAd
                    ? (r.Transport.TransportNeed.StartLocation != null ? r.Transport.TransportNeed.StartLocation.City : null)
                    : (r.Transport.TransportOffer != null && r.Transport.TransportOffer.StartLocation != null
                        ? r.Transport.TransportOffer.StartLocation.City
                        : null))
                : null,
            DestinationCity = r.Transport != null && r.Transport.TransportNeed != null
                ? (r.Transport.TransportNeed.IsAd
                    ? (r.Transport.TransportNeed.DestinationLocation != null ? r.Transport.TransportNeed.DestinationLocation.City : null)
                    : (r.Transport.TransportOffer != null && r.Transport.TransportOffer.DestinationLocation != null
                        ? r.Transport.TransportOffer.DestinationLocation.City
                        : null))
                : null,
            Rating = r.Rating,
            Comment = r.Comment,
            IsPublished = r.IsPublished,
            PublishedAt = r.PublishedAt,
            CreatedAt = r.CreatedAt
        });

    public async Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(
        Guid revieweeUserId,
        CancellationToken cancellationToken = default)
    {
        var stats = await GetRoleSplitRatingStatsForUserAsync(revieweeUserId, cancellationToken);
        return (stats.AverageRating, stats.ReviewCount);
    }

    public async Task<UserRatingStats> GetRoleSplitRatingStatsForUserAsync(
        Guid revieweeUserId,
        CancellationToken cancellationToken = default)
    {
        if (revieweeUserId == Guid.Empty)
        {
            return UserRatingStats.Empty;
        }

        var statsByUser = await UserRatingQueryHelper.GetStatsForUsersAsync(
            DbContext,
            [revieweeUserId],
            cancellationToken);

        return statsByUser.TryGetValue(revieweeUserId, out var stats)
            ? stats
            : UserRatingStats.Empty;
    }
}