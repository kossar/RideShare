namespace RideShare.Application.DTOs.Transport;

public sealed record RideLocationUpdatedEvent(
    Guid TransportOfferId,
    bool IsActive,
    double? Latitude,
    double? Longitude,
    double? Heading,
    DateTime? UpdatedAtUtc,
    DateTime? ExpiresAtUtc);