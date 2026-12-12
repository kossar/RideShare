namespace RideShare.Application.DTOs.TransportOffer;

public class StopLocationModel
{
    public Guid? Id { get; set; }
    public int OrderIndex { get; set; }
    public string City { get; set; } = default!;
    public string? Address { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public int? EstimatedOffsetMinutes { get; set; }
    public decimal? PriceFromStart { get; set; }
}