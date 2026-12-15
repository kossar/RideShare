using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public class RideCheckInModel
{
    [OpenApiStringEnum(typeof(ECheckInStatus))]
    public string Status { get; set; } = nameof(ECheckInStatus.None);
    public int? DelayMinutes { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}