using RideShare.Domain.Common;
using RideShare.Domain.ValueObjects;

namespace RideShare.Domain.Entities;

public class TransportOfferStop : DomainEntity
{
    public Guid TransportOfferId { get; set; }
    public TransportOffer? TransportOffer { get; set; }
    public int OrderIndex { get; set; }
    public string City { get; set; } = default!;
    public string? Address { get; set; }
    public GeoPoint? Coordinates { get; set; }
    public int? EstimatedOffsetMinutes { get; set; }
    public decimal? PriceFromStart { get; set; }
}