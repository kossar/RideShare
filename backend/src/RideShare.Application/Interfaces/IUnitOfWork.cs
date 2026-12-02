namespace RideShare.Application.Interfaces;

public interface IUnitOfWork
{
    ILocationRepository Locations { get; }
    IVehicleRepository Vehicles { get; }
    ITransportNeedRepository TransportNeeds { get; }
    ITransportOfferRepository TransportOffers { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}