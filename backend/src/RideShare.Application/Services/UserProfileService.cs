using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Review;
using RideShare.Application.Helpers;
using RideShare.Application.Interfaces;
using RideShare.Domain.Identity;

namespace RideShare.Application.Services;

/// <summary>
/// Service for reading non-PII public user trust profiles.
/// </summary>
public class UserProfileService : IUserProfileService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IFileStorageService? _fileStorageService;

    public UserProfileService(
        IUnitOfWork unitOfWork,
        IFileStorageService? fileStorageService = null)
    {
        _unitOfWork = unitOfWork;
        _fileStorageService = fileStorageService;
    }

    public async Task<ServiceResult<PublicUserProfileModel>> GetPublicProfileAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        Guid? viewerUserId = null,
        ReviewRoleFilter? role = null,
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
        var ratingStats = await _unitOfWork.Reviews.GetRoleSplitRatingStatsForUserAsync(
            userId,
            cancellationToken);
        var priorCompletedRidesWithViewer = viewerUserId.HasValue
            && viewerUserId.Value != Guid.Empty
            && viewerUserId.Value != userId
            ? await _unitOfWork.Transports.GetPriorCompletedRidesCountAsync(
                viewerUserId.Value,
                userId,
                cancellationToken)
            : 0;

        var filteredReviewCount = ratingStats.GetReviewCountForRole(role);
        var recentReviews = filteredReviewCount > 0
            ? await _unitOfWork.Reviews.GetPagedForUserAsync(
                userId,
                normalizedPage,
                normalizedPageSize,
                includeReviewerLastName: viewerUserId.HasValue,
                role: role,
                cancellationToken)
            : PaginationParams.EmptyResult<ReviewModel>(normalizedPage, normalizedPageSize, 0);

        var profile = new PublicUserProfileModel
        {
            Id = userInfo.Id,
            FirstName = userInfo.FirstName,
            AvatarUrl = _fileStorageService != null
                ? _fileStorageService.ResolvePublicUrl(userInfo.AvatarUrl)
                : userInfo.AvatarUrl,
            Bio = userInfo.Bio,
            Chattiness = TravelerProfileRules.FormatChattiness(userInfo.Chattiness),
            MusicPreference = TravelerProfileRules.FormatMusicPreference(userInfo.MusicPreference),
            SpokenLanguages = userInfo.SpokenLanguages ?? Array.Empty<string>(),
            MemberSince = userInfo.CreatedAt,
            EmailConfirmed = userInfo.EmailConfirmed,
            CompletedRidesCount = completedRidesCount,
            PriorCompletedRidesWithViewer = priorCompletedRidesWithViewer,
            NoShowCount = noShowCount,
            RecentReviews = recentReviews
        };
        UserRatingMapper.Apply(profile, ratingStats);
        UserReliabilityMapper.Apply(profile, reliabilityMetrics);

        return ServiceResult.Ok(profile);
    }
}