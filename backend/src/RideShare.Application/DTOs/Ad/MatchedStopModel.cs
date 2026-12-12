namespace RideShare.Application.DTOs.Ad;

public class MatchedStopModel
{
    public Guid? StopId { get; set; }
    public int OrderIndex { get; set; }
    public string City { get; set; } = default!;
    public string? Address { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int? EstimatedOffsetMinutes { get; set; }
    public bool IsRouteOrigin { get; set; }
    public bool IsRouteDestination { get; set; }
}