using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Interfaces;

public sealed record SavedAlertMatchCandidate(
    Guid AlertId,
    Guid UserId,
    string? Email,
    string FullName,
    string? OriginCity,
    string? DestinationCity,
    DateTime? FromDate,
    DateTime? ToDate,
    bool IsToDateWholeDay = false,
    string? PreferredLocale = null,
    ELuggageSize? LuggageSize = null,
    bool? PetsAllowed = null,
    bool? SmokingAllowed = null,
    bool? FlexiblePickup = null,
    decimal? MaxPrice = null);

public sealed record SavedAlertSnapshot(SavedAlertModel Model, bool IsToDateWholeDay);

public interface ISavedAlertRepository
{
    Task<PagedResult<SavedAlertModel>> GetPagedByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<PagedResult<SavedAlertSnapshot>> GetPagedSnapshotsByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<SavedAlertModel?> GetDtoByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<SavedAlertSnapshot?> GetSnapshotByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<SavedAlert?> GetByIdForUpdateAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<SavedAlert?> GetByIdForDeleteAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> CountActiveByUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavedAlertMatchCandidate>> GetMatchingCandidatesAsync(
        EAlertAdType targetAdType,
        Guid posterUserId,
        string originCity,
        string destinationCity,
        decimal price,
        int seatOrPersonCount,
        DateTime minStartAtUtc,
        DateTime maxStartAtUtc,
        ELuggageSize? luggageSize = null,
        bool? petsAllowed = null,
        bool? smokingAllowed = null,
        bool? flexiblePickup = null,
        IReadOnlyList<RouteStopInfo>? stopLocations = null,
        CancellationToken cancellationToken = default);

    Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    SavedAlert Add(SavedAlert entity);
    void Remove(SavedAlert entity);
}