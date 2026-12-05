using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Review;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class ReviewRepository : IReviewRepository
{
    private readonly AppDbContext _dbContext;

    public ReviewRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Reviews
            .AsNoTracking()
            .AnyAsync(r => !r.IsDeleted && r.ReviewerId == reviewerId && r.TransportId == transportId, cancellationToken);
    }

    public Task<ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Reviews
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.Id == id)
            .Select(r => new ReviewModel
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
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<UserRatingSummaryModel> GetSummaryForUserAsync(
        Guid revieweeUserId,
        int recentLimit,
        CancellationToken cancellationToken = default)
    {
        var (avg, count) = await GetRatingStatsForUserAsync(revieweeUserId, cancellationToken);
        if (count == 0)
        {
            return new UserRatingSummaryModel
            {
                AverageRating = null,
                ReviewCount = 0,
                RecentReviews = Array.Empty<ReviewModel>()
            };
        }

        var recent = await _dbContext.Reviews
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.RevieweeId == revieweeUserId)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Take(recentLimit)
            .Select(r => new ReviewModel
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
            })
            .ToListAsync(cancellationToken);

        return new UserRatingSummaryModel
        {
            AverageRating = avg,
            ReviewCount = count,
            RecentReviews = recent
        };
    }

    public async Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(
        Guid revieweeUserId,
        CancellationToken cancellationToken = default)
    {
        var stats = await _dbContext.Reviews
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.RevieweeId == revieweeUserId)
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

    public Review Add(Review review) => _dbContext.Reviews.Add(review).Entity;
}