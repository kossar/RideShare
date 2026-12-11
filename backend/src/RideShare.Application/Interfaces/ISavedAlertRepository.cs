using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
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
    string? PreferredLocale = null);

public interface ISavedAlertRepository
{
    Task<PagedResult<SavedAlertModel>> GetPagedByUserAsync(
        Guid userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<SavedAlertModel?> GetDtoByIdAsync(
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
        CancellationToken cancellationToken = default);

    Task<int> SoftDeleteByUserIdAsync(
        Guid userId,
        DateTime deletedAtUtc,
        CancellationToken cancellationToken = default);

    SavedAlert Add(SavedAlert entity);
    void Remove(SavedAlert entity);
}