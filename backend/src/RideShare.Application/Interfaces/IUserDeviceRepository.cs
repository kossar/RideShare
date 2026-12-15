using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public sealed record UserPushTarget(
    Guid UserId,
    string Platform,
    string PushToken,
    string? Locale = null);

public interface IUserDeviceRepository
{
    Task<PagedResult<UserDeviceModel>> GetPagedForUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<UserDevice?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<UserDevice?> GetActiveByPushTokenAsync(
        string pushToken,
        CancellationToken cancellationToken = default);

    Task<UserDevice?> GetActiveByUserAndPushTokenAsync(
        Guid userId,
        string pushToken,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UserPushTarget>> GetPushTargetsForUsersAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default);

    UserDevice Add(UserDevice device);

    void Detach(UserDevice device);

    Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> SoftDeleteBySessionFamilyAsync(
        Guid userId,
        Guid sessionFamilyId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> SoftDeleteOtherSessionFamiliesAsync(
        Guid userId,
        Guid currentSessionFamilyId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> SoftDeleteByPushTokenAsync(
        string pushToken,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);
}