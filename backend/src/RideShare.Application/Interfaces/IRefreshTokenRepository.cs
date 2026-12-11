using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IRefreshTokenRepository
{
    RefreshToken Add(RefreshToken entity);

    Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken cancellationToken = default);

    Task<RefreshToken?> GetByTokenHashReadOnlyAsync(string tokenHash, CancellationToken cancellationToken = default);

    Task<bool> TryMarkRotatedAsync(
        Guid id,
        DateTime revokedAtUtc,
        string replacedByTokenHash,
        CancellationToken cancellationToken = default);

    Task<RefreshToken?> GetActiveSessionByIdOrFamilyAsync(
        Guid id,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<bool> IsSessionActiveAsync(
        Guid userId,
        Guid familyId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<PagedResult<SessionModel>> GetActiveSessionsAsync(
        Guid userId,
        Guid? currentSessionId,
        DateTime utcNow,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<int> RevokeFamilyAsync(
        Guid familyId,
        Guid userId,
        DateTime revokedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> RevokeOtherFamiliesAsync(
        Guid userId,
        Guid currentFamilyId,
        DateTime revokedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> RevokeAllForUserAsync(
        Guid userId,
        DateTime revokedAtUtc,
        CancellationToken cancellationToken = default);
}