using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Review;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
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

    public async Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(
        Guid transportId,
        CancellationToken cancellationToken = default)
    {
        var reviewerIds = await ReadOnlyQueryable
            .Where(r => r.TransportId == transportId)
            .Select(r => r.ReviewerId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return reviewerIds.ToHashSet();
    }

    public Task<ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ProjectToModel(ReadOnlyQueryable.Where(r => r.Id == id))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<UserRatingSummaryModel> GetSummaryForUserAsync(
        Guid revieweeUserId,
        int recentLimit,
        CancellationToken cancellationToken = default)
    {
        var emailConfirmed = await DbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == revieweeUserId && !u.IsDeleted)
            .Select(u => u.EmailConfirmed)
            .FirstOrDefaultAsync(cancellationToken);

        var (avg, count) = await GetRatingStatsForUserAsync(revieweeUserId, cancellationToken);
        if (count == 0)
        {
            return new UserRatingSummaryModel
            {
                AverageRating = null,
                ReviewCount = 0,
                EmailConfirmed = emailConfirmed,
                RecentReviews = Array.Empty<ReviewModel>()
            };
        }

        var recent = await ProjectToModel(
                ReadOnlyQueryable
                    .Where(r => r.RevieweeId == revieweeUserId)
                    .OrderByDescending(r => r.CreatedAt)
                    .ThenByDescending(r => r.Id)
                    .Take(recentLimit))
            .ToListAsync(cancellationToken);

        return new UserRatingSummaryModel
        {
            AverageRating = avg,
            ReviewCount = count,
            EmailConfirmed = emailConfirmed,
            RecentReviews = recent
        };
    }

    public async Task<PagedResult<ReviewModel>> GetPagedForUserAsync(
        Guid revieweeUserId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable.Where(r => r.RevieweeId == revieweeUserId);
        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0)
        {
            return new PagedResult<ReviewModel>
            {
                Items = Array.Empty<ReviewModel>(),
                Page = page,
                PageSize = pageSize,
                TotalCount = 0
            };
        }

        var items = await ProjectToModel(
                query
                    .OrderByDescending(r => r.CreatedAt)
                    .ThenByDescending(r => r.Id)
                    .Skip((page - 1) * pageSize)
                    .Take(pageSize))
            .ToListAsync(cancellationToken);

        return new PagedResult<ReviewModel>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    private static IQueryable<ReviewModel> ProjectToModel(IQueryable<Review> query) =>
        query.Select(r => new ReviewModel
        {
            Id = r.Id,
            TransportId = r.TransportId,
            ReviewerId = r.ReviewerId,
            ReviewerName = r.Reviewer != null
                ? (r.Reviewer.FirstName + " " + r.Reviewer.LastName).Trim()
                : string.Empty,
            RevieweeId = r.RevieweeId,
            Rating = r.Rating,
            Comment = r.Comment,
            CreatedAt = r.CreatedAt
        });

    public async Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(
        Guid revieweeUserId,
        CancellationToken cancellationToken = default)
    {
        var stats = await ReadOnlyQueryable
            .Where(r => r.RevieweeId == revieweeUserId)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Count = g.Count(),
                Average = g.Average(r => (double)r.Rating)
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (stats == null || stats.Count == 0)
        {
            return (null, 0);
        }

        return (Math.Round(stats.Average, 1), stats.Count);
    }
}