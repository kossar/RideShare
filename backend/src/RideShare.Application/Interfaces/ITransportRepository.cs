using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Interfaces;

public sealed record TransportChatAccessInfo(
    Guid Id,
    ETransportStatus Status,
    Guid NeedUserId,
    Guid OfferUserId,
    Guid TargetAdId,
    bool IsNeedAd);

public sealed record TransportReviewAccessInfo(
    Guid Id,
    ETransportStatus Status,
    Guid NeedUserId,
    Guid OfferUserId,
    DateTime StartAt);

public sealed record DueRideCompletionInfo(
    Guid TransportId,
    Guid PassengerUserId,
    string? PassengerEmail,
    string PassengerFullName,
    bool PassengerIsDeleted,
    Guid DriverUserId,
    string? DriverEmail,
    string DriverFullName,
    bool DriverIsDeleted,
    string OriginCity,
    string DestinationCity,
    DateTime StartAtUtc,
    Guid TransportNeedId = default,
    Guid TransportOfferId = default);

public interface ITransportRepository
{
    Task<IReadOnlyList<TransportMatchModel>> GetMatchesForNeedAsync(
        Guid needId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TransportMatchModel>> GetMatchesForOfferAsync(
        Guid offerId,
        Guid? onlySubmitterUserId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<TransportMatchModel?> GetMatchDtoByIdAsync(
        Guid id,
        Guid viewerUserId,
        CancellationToken cancellationToken = default);

    Task<Transport?> GetByIdForDecisionAsync(Guid id, CancellationToken cancellationToken = default);
    Task LockParentListingForDecisionAsync(Transport transport, CancellationToken cancellationToken = default);
    Task<TransportChatAccessInfo?> GetChatAccessInfoAsync(Guid id, CancellationToken cancellationToken = default);
    Task<TransportReviewAccessInfo?> GetReviewAccessInfoAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> HasActiveSubmissionForNeedAsync(Guid needId, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> HasActiveSubmissionForOfferAsync(Guid offerId, Guid userId, CancellationToken cancellationToken = default);
    Task<bool> HasAcceptedMatchForNeedAsync(Guid needId, CancellationToken cancellationToken = default);
    Task<int> GetAcceptedSeatCountForOfferAsync(Guid offerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScheduleItemModel>> GetScheduleAsync(
        Guid userId,
        int limit,
        bool includePast = false,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ScheduleItemModel>> GetSchedulePagedAsync(
        Guid userId,
        int page,
        int pageSize,
        bool includePast = false,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DueRideCompletionInfo>> GetDueForCompletionAsync(
        DateTime cutoffUtc,
        int batchSize,
        CancellationToken cancellationToken = default);

    Task<bool> TryMarkAsCompletedAsync(
        Guid transportId,
        DateTime completedAtUtc,
        CancellationToken cancellationToken = default);

    Task<int> GetCompletedRidesCountForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Transport Add(Transport transport);
}