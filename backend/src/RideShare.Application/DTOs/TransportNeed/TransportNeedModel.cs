using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Location;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.TransportNeed;

public class TransportNeedModel
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? ScheduleId { get; set; }
    public Guid? StartLocationId { get; set; }
    public Guid? DestinationLocationId { get; set; }
    public MaskedLocationModel? StartLocation { get; set; }
    public MaskedLocationModel? DestinationLocation { get; set; }
    public int PersonCount { get; set; }
    public decimal Price { get; set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsOwner { get; set; }
    public int PriorCompletedRidesWithViewer { get; set; }
    public bool ContactUnlocked { get; set; }
    public int ActiveMatchCount { get; set; }
    public PosterContactModel? Poster { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
}