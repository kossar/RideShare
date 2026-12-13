using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public sealed record RideCheckInUpdatedEvent(
    Guid TransportId,
    Guid TransportNeedId,
    Guid TransportOfferId,
    [property: OpenApiStringEnum("Driver", "Passenger")] string ParticipantRole,
    Guid ActorUserId,
    [property: OpenApiStringEnum(typeof(ECheckInStatus))] string Status,
    int? DelayMinutes,
    DateTime UpdatedAtUtc);