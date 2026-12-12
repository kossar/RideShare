using RideShare.Application.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.TransportNeed;

public class CreateUpdateTransportNeedModel : ITransportNeedRequest
{
    public Guid? StartLocationId { get; set; }
    public Guid? DestinationLocationId { get; set; }
    public CreateUpdateLocationModel? StartLocation { get; set; }
    public CreateUpdateLocationModel? DestinationLocation { get; set; }
    public bool? SaveStartLocationToProfile { get; set; }
    public bool? SaveDestinationLocationToProfile { get; set; }
    public int PersonCount { get; set; }
    public decimal Price { get; set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public List<DateTime>? RecurrenceDates { get; set; }
    public string? ScheduleName { get; set; }
}