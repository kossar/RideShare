using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.TransportNeed;

namespace RideShare.Application.Services;

public interface ITransportNeedService
{
    Task<IReadOnlyList<TransportAdListModel>> GetPublicAdsAsync(Guid? viewerUserId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TransportAdListModel>> GetUserAdsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<TransportNeedModel?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportNeedModel> CreateAsync(CreateUpdateTransportNeedModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid id, TransportNeedModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);
}