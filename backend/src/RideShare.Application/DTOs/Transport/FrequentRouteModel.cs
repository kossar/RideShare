using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Transport;

public class FrequentRouteModel
{
    public Guid? OriginLocationId { get; set; }
    public string OriginCity { get; set; } = default!;
    public string? OriginAddress { get; set; }
    public Guid? DestinationLocationId { get; set; }
    public string DestinationCity { get; set; } = default!;
    public string? DestinationAddress { get; set; }

    [OpenApiStringEnum("Driver", "Passenger")]
    public string Role { get; set; } = default!;

    [OpenApiStringEnum("Offer", "Need")]
    public string SourceAdType { get; set; } = default!;
    public Guid SourceAdId { get; set; }
    public decimal TypicalPrice { get; set; }
    public int TypicalSeats { get; set; }
    public int TripCount { get; set; }
    public DateTime LastTraveledAt { get; set; }
}