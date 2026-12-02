using RideShare.Application.DTOs.Location;

namespace RideShare.Application.DTOs.TransportNeed;

public class CreateUpdateTransportNeedModel
{
    public CreateUpdateLocationModel StartLocation { get; set; } = default!;
    public CreateUpdateLocationModel DestinationLocation { get; set; } = default!;
    public int PersonCount { get; set; }
    public decimal Price { get; set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }
}