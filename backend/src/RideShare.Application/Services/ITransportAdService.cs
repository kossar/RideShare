using RideShare.Application.DTOs.Ad;

namespace RideShare.Application.Services;

public interface ITransportAdService
{
    Task<IReadOnlyList<TransportAdListModel>> GetLatestAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default);
}