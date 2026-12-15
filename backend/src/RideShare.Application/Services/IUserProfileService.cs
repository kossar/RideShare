using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Review;

namespace RideShare.Application.Services;

public interface IUserProfileService
{
    Task<ServiceResult<PublicUserProfileModel>> GetPublicProfileAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        Guid? viewerUserId = null,
        ReviewRoleFilter? role = null,
        CancellationToken cancellationToken = default);
}