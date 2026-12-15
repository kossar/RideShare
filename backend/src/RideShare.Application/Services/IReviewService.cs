using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface IReviewService
{
    Task<ServiceResult<ReviewModel>> CreateAsync(
        CreateReviewRequest request,
        Guid reviewerUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<UserRatingSummaryModel>> GetForUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        Guid? viewerUserId = null,
        ReviewRoleFilter? role = null,
        CancellationToken cancellationToken = default);

    Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}