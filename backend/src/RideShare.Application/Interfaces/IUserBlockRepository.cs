using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IUserBlockRepository
{
    Task<PagedResult<BlockedUserModel>> GetPagedByBlockerAsync(
        Guid blockerId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<BlockedUserModel?> GetDtoByIdAsync(
        Guid id,
        Guid blockerId,
        CancellationToken cancellationToken = default);

    Task<UserBlock?> GetActiveBlockAsync(
        Guid blockerId,
        Guid targetId,
        CancellationToken cancellationToken = default);

    Task<bool> IsBlockedAsync(
        Guid blockerId,
        Guid blockedUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(
        Guid actingUserId,
        IReadOnlyCollection<Guid> candidateUserIds,
        CancellationToken cancellationToken = default);

    Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    UserBlock Add(UserBlock userBlock);
    void Remove(UserBlock userBlock);
}