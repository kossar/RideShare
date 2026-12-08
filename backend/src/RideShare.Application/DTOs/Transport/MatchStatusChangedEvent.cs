namespace RideShare.Application.DTOs.Transport;

public sealed record MatchStatusChangedEvent(
    Guid TransportId,
    Guid TransportNeedId,
    Guid TransportOfferId,
    string Status,
    DateTime OccurredAtUtc);