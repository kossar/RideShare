using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;

namespace RideShare.Application.Services;

public class TransportAdService : ITransportAdService
{
    private readonly IUnitOfWork _unitOfWork;

    public TransportAdService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<IReadOnlyList<TransportAdListModel>> GetLatestAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default)
    {
        var clampedCount = PaginationParams.ClampLatestCount(count);
        var needs = await _unitOfWork.TransportNeeds.GetLatestActiveAdsAsync(clampedCount, viewerUserId, cancellationToken);
        var offers = await _unitOfWork.TransportOffers.GetLatestActiveAdsAsync(clampedCount, viewerUserId, cancellationToken);

        return needs
            .Concat(offers)
            .OrderByDescending(ad => ad.CreatedAt)
            .Take(clampedCount)
            .ToList();
    }
}