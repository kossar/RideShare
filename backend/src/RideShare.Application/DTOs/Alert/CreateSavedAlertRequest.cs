using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Alert;

public class CreateSavedAlertRequest
{
    [OpenApiStringEnum(typeof(EAlertAdType))]
    public string AdType { get; set; } = "Offer";
    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public ApiDateInput? FromDate { get; set; }
    public ApiDateInput? ToDate { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }
}