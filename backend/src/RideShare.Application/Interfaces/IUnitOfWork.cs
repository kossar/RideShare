using RideShare.Application.DTOs.Common;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IUnitOfWork
{
    ILocationRepository Locations { get; }
    IVehicleRepository Vehicles { get; }
    ITransportNeedRepository TransportNeeds { get; }
    ITransportOfferRepository TransportOffers { get; }
    IOfferWaitlistRepository OfferWaitlists => NullOfferWaitlistRepository.Instance;
    ITransportRepository Transports { get; }
    IChatMessageRepository ChatMessages { get; }
    INotificationRepository Notifications { get; }
    INotificationPreferenceRepository NotificationPreferences { get; }
    IDepartureReminderLogRepository DepartureReminderLogs { get; }
    ITripShareRepository TripShares { get; }
    IUserDeviceRepository UserDevices { get; }
    IReviewRepository Reviews { get; }
    IReportRepository Reports { get; }
    IFaqRepository Faqs { get; }
    ISavedAlertRepository SavedAlerts { get; }
    IUserBlockRepository UserBlocks { get; }
    IRefreshTokenRepository RefreshTokens { get; }
    IUserRepository Users { get; }

    Schedule AddSchedule(Schedule schedule);
    void Detach(object entity);
    void ClearChangeTracker();
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default);
    Task<ServiceResult> ExecuteInTransactionAsync(
        Func<CancellationToken, Task<ServiceResult>> action,
        CancellationToken cancellationToken = default);
    Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<ServiceResult<T>>> action,
        CancellationToken cancellationToken = default) where T : notnull;
}