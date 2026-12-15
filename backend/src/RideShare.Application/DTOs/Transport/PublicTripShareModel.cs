using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public class PublicTripShareModel
{
    public string OriginCity { get; set; } = default!;
    public string DestinationCity { get; set; } = default!;
    public IReadOnlyList<string> StopCities { get; set; } = Array.Empty<string>();
    public DateTime StartAt { get; set; }

    [OpenApiStringEnum(typeof(ETransportStatus))]
    public string Status { get; set; } = default!;

    public string DriverFirstName { get; set; } = default!;
    public string? VehicleMake { get; set; }
    public string? VehicleModel { get; set; }
    public string? VehiclePlate { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}