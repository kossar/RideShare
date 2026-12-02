using RideShare.Application.DTOs.Ad;
using RideShare.Application.Interfaces;
using RideShare.Application.Mappings;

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
        var needs = await _unitOfWork.TransportNeeds.GetLatestActiveAdsAsync(count, cancellationToken);
        var offers = await _unitOfWork.TransportOffers.GetLatestActiveAdsAsync(count, cancellationToken);

        return needs
            .Select(n => n.ToAdListDto(viewerUserId))
            .Concat(offers.Select(o => o.ToAdListDto(viewerUserId)))
            .OrderByDescending(ad => ad.CreatedAt)
            .Take(count)
            .ToList();
    }
}