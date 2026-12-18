using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;
using RideShare.Infrastructure.Services;

namespace RideShare.Infrastructure.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly AppDbContext _dbContext;
    private readonly IIdempotencyMutationState? _mutationState;

    public UnitOfWork(
        AppDbContext dbContext,
        IIdempotencyMutationState? mutationState = null,
        TimeProvider? timeProvider = null,
        PendingMatchTimingOptions? pendingMatchTimingOptions = null,
        IOptions<RideCompletionOptions>? rideCompletionOptions = null,
        IFileStorageService? fileStorageService = null)
    {
        _dbContext = dbContext;
        _mutationState = mutationState;
        if (_mutationState != null)
        {
            _dbContext.SavedChanges += OnDbContextSavedChanges;
        }

        Locations = new LocationRepository(dbContext);
        Vehicles = new VehicleRepository(dbContext);
        TransportNeeds = new TransportNeedRepository(dbContext, timeProvider, fileStorageService);
        TransportOffers = new TransportOfferRepository(dbContext, timeProvider, fileStorageService);
        OfferWaitlists = new OfferWaitlistRepository(dbContext, timeProvider);
        Transports = new TransportRepository(
            dbContext,
            mutationState,
            timeProvider,
            pendingMatchTimingOptions,
            rideCompletionOptions?.Value,
            fileStorageService);
        ChatMessages = new ChatMessageRepository(dbContext);
        Notifications = new NotificationRepository(dbContext);
        NotificationPreferences = new NotificationPreferenceRepository(dbContext);
        DepartureReminderLogs = new DepartureReminderLogRepository(dbContext);
        TripShares = new TripShareRepository(dbContext);
        UserDevices = new UserDeviceRepository(dbContext);
        Reviews = new ReviewRepository(dbContext);
        Reports = new ReportRepository(dbContext);
        Faqs = new FaqRepository(dbContext);
        SavedAlerts = new SavedAlertRepository(dbContext, timeProvider);
        UserBlocks = new UserBlockRepository(dbContext);
        RefreshTokens = new RefreshTokenRepository(dbContext);
        Users = new UserRepository(dbContext, timeProvider);
    }

    public ILocationRepository Locations { get; }
    public IVehicleRepository Vehicles { get; }
    public ITransportNeedRepository TransportNeeds { get; }
    public ITransportOfferRepository TransportOffers { get; }
    public IOfferWaitlistRepository OfferWaitlists { get; }
    public ITransportRepository Transports { get; }
    public IChatMessageRepository ChatMessages { get; }
    public INotificationRepository Notifications { get; }
    public INotificationPreferenceRepository NotificationPreferences { get; }
    public IDepartureReminderLogRepository DepartureReminderLogs { get; }
    public ITripShareRepository TripShares { get; }
    public IUserDeviceRepository UserDevices { get; }
    public IReviewRepository Reviews { get; }
    public IReportRepository Reports { get; }
    public IFaqRepository Faqs { get; }
    public ISavedAlertRepository SavedAlerts { get; }
    public IUserBlockRepository UserBlocks { get; }
    public IRefreshTokenRepository RefreshTokens { get; }
    public IUserRepository Users { get; }

    public Schedule AddSchedule(Schedule schedule) => _dbContext.Schedule.Add(schedule).Entity;

    public void Detach(object entity) => _dbContext.Entry(entity).State = EntityState.Detached;

    public void ClearChangeTracker() => _dbContext.ChangeTracker.Clear();

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pgEx)
        {
            throw new UniqueConstraintViolationException(pgEx.ConstraintName, ex);
        }
    }

    public Task<T> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default) =>
        ExecuteInTransactionCoreAsync(action, static _ => true, cancellationToken);

    public Task<ServiceResult> ExecuteInTransactionAsync(
        Func<CancellationToken, Task<ServiceResult>> action,
        CancellationToken cancellationToken = default) =>
        ExecuteInTransactionCoreAsync(action, static result => result.IsSuccess, cancellationToken);

    public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(
        Func<CancellationToken, Task<ServiceResult<T>>> action,
        CancellationToken cancellationToken = default) where T : notnull =>
        ExecuteInTransactionCoreAsync(action, static result => result.IsSuccess, cancellationToken);

    private async Task<TResult> ExecuteInTransactionCoreAsync<TResult>(
        Func<CancellationToken, Task<TResult>> action,
        Func<TResult, bool> shouldCommit,
        CancellationToken cancellationToken)
    {
        if (!_dbContext.Database.IsRelational())
        {
            var nonRelationalResult = await action(cancellationToken);
            if (!shouldCommit(nonRelationalResult))
            {
                _dbContext.ChangeTracker.Clear();
            }

            return nonRelationalResult;
        }

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
            _mutationState?.BeginTransaction();
            try
            {
                var result = await action(cancellationToken);
                if (shouldCommit(result))
                {
                    await transaction.CommitAsync(cancellationToken);
                    _mutationState?.CommitTransaction();
                }
                else
                {
                    await transaction.RollbackAsync(cancellationToken);
                    _dbContext.ChangeTracker.Clear();
                }

                return result;
            }
            finally
            {
                _mutationState?.EndTransaction();
            }
        });
    }

    private void OnDbContextSavedChanges(object? sender, SavedChangesEventArgs args)
    {
        if (args.EntitiesSavedCount > 0)
        {
            _mutationState?.RecordWrite();
        }
    }
}