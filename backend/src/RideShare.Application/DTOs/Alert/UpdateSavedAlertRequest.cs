using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Alert;

public class UpdateSavedAlertRequest : ISavedAlertRequest
{
    [OpenApiStringEnum(typeof(EAlertAdType))]
    public string AdType { get; set; } = "Offer";
    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public ApiDateInput? FromDate { get; set; }
    public ApiDateInput? ToDate { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
}