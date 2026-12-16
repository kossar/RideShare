using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public class CheckInTransportRequest
{
    [OpenApiStringEnum(
        nameof(ECheckInStatus.Confirmed),
        nameof(ECheckInStatus.OnTheWay),
        nameof(ECheckInStatus.ArrivedAtPickup),
        nameof(ECheckInStatus.RunningLate))]
    public string Status { get; set; } = default!;

    public int? DelayMinutes { get; set; }
}