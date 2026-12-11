using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public sealed record MatchStatusChangedEvent(
    Guid TransportId,
    Guid TransportNeedId,
    Guid TransportOfferId,
    [property: OpenApiStringEnum(typeof(ETransportStatus))] string Status,
    DateTime OccurredAtUtc);