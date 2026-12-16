using RideShare.Domain.Common;
using RideShare.Domain.Identity;
using RideShare.Domain.ValueObjects;

namespace RideShare.Domain.Entities;

public class Location : DomainEntity, ISnapshotEntity<Location>
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public string Country { get; set; } = default!;
    public string? Province { get; set; }
    public string City { get; set; } = default!;
    public string Address { get; set; } = default!;
    public string? Description { get; set; }
    public GeoPoint? Coordinates { get; set; }
    public bool IsSnapshot { get; set; }

    public ICollection<TransportOffer>? TransportOfferStartLocations { get; set; }
    public ICollection<TransportOffer>? TransportOfferDestinationLocations { get; set; }
    public ICollection<TransportNeed>? TransportNeedStartLocations { get; set; }
    public ICollection<TransportNeed>? TransportNeedDestinationLocations { get; set; }

    public Location CreateSnapshotCopyForUser(Guid userId) => new()
    {
        Id = Guid.Empty,
        UserId = userId,
        Country = Country,
        Province = Province,
        City = City,
        Address = Address,
        Description = Description,
        Coordinates = Coordinates is null ? null : GeoPoint.Create(Coordinates.Latitude, Coordinates.Longitude),
        IsSnapshot = true
    };
}