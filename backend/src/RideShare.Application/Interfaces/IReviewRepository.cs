using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Review;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IReviewRepository
{
    Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default);
    async Task<(bool HasActiveReview, bool HasModeratedReview)> GetSubmissionBlockStateAsync(
        Guid reviewerId,
        Guid transportId,
        CancellationToken cancellationToken = default) =>
        (await ExistsAsync(reviewerId, transportId, cancellationToken), false);
    Task<Review?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult<Review?>(null);
    Task<Review?> GetCounterpartReviewForTransportAsync(
        Guid transportId,
        Guid actingReviewerId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<Review?>(null);
    Task<int> PublishExpiredWindowReviewsAsync(
        DateTime windowCutoffUtc,
        DateTime publishedAtUtc,
        int batchSize,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);
    void Remove(Review review) { }
    Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(Guid transportId, CancellationToken cancellationToken = default);
    Task<ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<UserRatingSummaryModel> GetSummaryForUserAsync(
        Guid revieweeUserId,
        int page,
        int pageSize,
        bool includeReviewerLastName = false,
        CancellationToken cancellationToken = default);
    Task<PagedResult<ReviewModel>> GetPagedForUserAsync(
        Guid revieweeUserId,
        int page,
        int pageSize,
        bool includeReviewerLastName = false,
        CancellationToken cancellationToken = default);
    Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid revieweeUserId, CancellationToken cancellationToken = default);
    Review Add(Review review);
}