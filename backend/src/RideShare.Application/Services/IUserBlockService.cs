using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface IUserBlockService
{
    Task<PagedResult<BlockedUserModel>> GetBlocksAsync(
        Guid blockerId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<BlockedUserModel>> BlockUserAsync(
        Guid blockerId,
        CreateUserBlockRequest request,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<bool>> UnblockUserAsync(
        Guid blockerId,
        Guid blockedUserId,
        CancellationToken cancellationToken = default);
}