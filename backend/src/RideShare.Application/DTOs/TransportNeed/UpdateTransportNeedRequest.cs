using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Location;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.TransportNeed;

public interface ITransportNeedRequest
{
    Guid? StartLocationId { get; }
    Guid? DestinationLocationId { get; }
    CreateUpdateLocationModel? StartLocation { get; }
    CreateUpdateLocationModel? DestinationLocation { get; }
    int PersonCount { get; }
    decimal Price { get; }
    string? Description { get; }
    DateTime StartAt { get; }
    string? LuggageSize { get; }
}

public class UpdateTransportNeedRequest : ITransportNeedRequest, IHasOptionalId
{
    public Guid? Id { get; set; }
    public Guid? StartLocationId { get; set; }
    public Guid? DestinationLocationId { get; set; }
    public CreateUpdateLocationModel? StartLocation { get; set; }
    public CreateUpdateLocationModel? DestinationLocation { get; set; }
    public int PersonCount { get; set; }
    public decimal Price { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }

    [OpenApiStringEnum(typeof(ELuggageSize))]
    public string? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
}