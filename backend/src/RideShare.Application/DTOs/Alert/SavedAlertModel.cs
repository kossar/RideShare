using RideShare.Application.Common;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Alert;

public class SavedAlertModel
{
    public Guid Id { get; set; }

    [OpenApiStringEnum(typeof(EAlertAdType))]
    public string AdType { get; set; } = default!;
    public string? OriginCity { get; set; }
    public string? DestinationCity { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MinSeats { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public int MatchingActiveCount { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}