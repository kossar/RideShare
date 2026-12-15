using RideShare.Application.DTOs.Transport;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface ITripShareRepository
{
    Task<TripShare?> GetActiveByTransportAndUserAsync(
        Guid transportId,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<PublicTripShareModel?> GetPublicByTokenAsync(
        string token,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<int> RevokeActiveForTransportAndUserAsync(
        Guid transportId,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<int> RevokeExpiredForTransportAndUserAsync(
        Guid transportId,
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);

    Task<int> RevokeAllForUserAsync(
        Guid userId,
        DateTime utcNow,
        CancellationToken cancellationToken = default);

    Task<int> ExpireActiveForTransportsAsync(
        IReadOnlyCollection<Guid> transportIds,
        DateTime maxExpiresAtUtc,
        CancellationToken cancellationToken = default);

    TripShare Add(TripShare share);
}