using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Review;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

/// <summary>
/// Service for reading non-PII public user trust profiles.
/// </summary>
public class UserProfileService : IUserProfileService
{
    private readonly IUnitOfWork _unitOfWork;

    public UserProfileService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<ServiceResult<PublicUserProfileModel>> GetPublicProfileAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        Guid? viewerUserId = null,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            return ServiceResult.NotFound<PublicUserProfileModel>("User not found.");
        }

        var userInfo = await _unitOfWork.Users.GetPublicProfileInfoAsync(userId, cancellationToken);
        if (userInfo == null)
        {
            return ServiceResult.NotFound<PublicUserProfileModel>("User not found.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var completedRidesCount = await _unitOfWork.Transports.GetCompletedRidesCountForUserAsync(
            userId,
            cancellationToken);
        var noShowCount = await _unitOfWork.Transports.GetNoShowCountForUserAsync(
            userId,
            cancellationToken);
        var reliabilityMetrics = await _unitOfWork.Transports.GetReliabilityMetricsForUserAsync(
            userId,
            cancellationToken);
        var (averageRating, reviewCount) = await _unitOfWork.Reviews.GetRatingStatsForUserAsync(
            userId,
            cancellationToken);

        var recentReviews = reviewCount > 0
            ? await _unitOfWork.Reviews.GetPagedForUserAsync(
                userId,
                normalizedPage,
                normalizedPageSize,
                includeReviewerLastName: viewerUserId.HasValue,
                cancellationToken)
            : new PagedResult<ReviewModel>
            {
                Items = Array.Empty<ReviewModel>(),
                Page = normalizedPage,
                PageSize = normalizedPageSize,
                TotalCount = 0
            };

        var profile = new PublicUserProfileModel
        {
            Id = userInfo.Id,
            FirstName = userInfo.FirstName,
            AvatarUrl = userInfo.AvatarUrl,
            MemberSince = userInfo.CreatedAt,
            EmailConfirmed = userInfo.EmailConfirmed,
            CompletedRidesCount = completedRidesCount,
            NoShowCount = noShowCount,
            AverageRating = averageRating,
            ReviewCount = reviewCount,
            RecentReviews = recentReviews
        };
        UserReliabilityMapper.Apply(profile, reliabilityMetrics);

        return ServiceResult.Ok(profile);
    }
}