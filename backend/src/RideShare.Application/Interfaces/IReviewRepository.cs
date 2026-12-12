using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Review;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IReviewRepository
{
    Task<bool> ExistsAsync(Guid reviewerId, Guid transportId, CancellationToken cancellationToken = default);
    Task<Review?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult<Review?>(null);
    void Remove(Review review) { }
    Task<HashSet<Guid>> GetReviewerIdsForTransportAsync(Guid transportId, CancellationToken cancellationToken = default);
    Task<ReviewModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<UserRatingSummaryModel> GetSummaryForUserAsync(
        Guid revieweeUserId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
    Task<PagedResult<ReviewModel>> GetPagedForUserAsync(Guid revieweeUserId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid revieweeUserId, CancellationToken cancellationToken = default);
    Review Add(Review review);
}