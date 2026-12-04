using RideShare.Application.DTOs.Location;

namespace RideShare.Application.DTOs.TransportNeed;

public class CreateUpdateTransportNeedModel
{
    public Guid? StartLocationId { get; set; }
    public Guid? DestinationLocationId { get; set; }
    public CreateUpdateLocationModel? StartLocation { get; set; }
    public CreateUpdateLocationModel? DestinationLocation { get; set; }
    public int PersonCount { get; set; }
    public decimal Price { get; set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }
    public List<DateTime>? RecurrenceDates { get; set; }
    public string? ScheduleName { get; set; }
}