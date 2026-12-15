using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;

namespace RideShare.Application.Interfaces;

public interface IIdentityAdminGateway
{
    Task<ServiceResult<AdminUserModel>> LockUserAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<AdminUserModel>> UnlockUserAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<AdminUserModel>> GetAdminUserAsync(
        Guid targetUserId,
        CancellationToken cancellationToken = default);
}