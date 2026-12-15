using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Services;

public interface IUserProfileService
{
    Task<ServiceResult<PublicUserProfileModel>> GetPublicProfileAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        Guid? viewerUserId = null,
        CancellationToken cancellationToken = default);
}