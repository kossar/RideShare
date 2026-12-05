using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _dbContext;

    public UnitOfWork(AppDbContext dbContext)
    {
        _dbContext = dbContext;
        Locations = new LocationRepository(dbContext);
        Vehicles = new VehicleRepository(dbContext);
        TransportNeeds = new TransportNeedRepository(dbContext);
        TransportOffers = new TransportOfferRepository(dbContext);
        Transports = new TransportRepository(dbContext);
        ChatMessages = new ChatMessageRepository(dbContext);
        Notifications = new NotificationRepository(dbContext);
        Reviews = new ReviewRepository(dbContext);
        Reports = new ReportRepository(dbContext);
        Faqs = new FaqRepository(dbContext);
    }

    public ILocationRepository Locations { get; }
    public IVehicleRepository Vehicles { get; }
    public ITransportNeedRepository TransportNeeds { get; }
    public ITransportOfferRepository TransportOffers { get; }
    public ITransportRepository Transports { get; }
    public IChatMessageRepository ChatMessages { get; }
    public INotificationRepository Notifications { get; }
    public IReviewRepository Reviews { get; }
    public IReportRepository Reports { get; }
    public IFaqRepository Faqs { get; }

    public Schedule AddSchedule(Schedule schedule) => _dbContext.Schedule.Add(schedule).Entity;

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        _dbContext.SaveChangesAsync(cancellationToken);
}