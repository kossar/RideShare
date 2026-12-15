using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class TransportOffer : DomainEntity, IRidePreferences, IUserOwned, IHasStartAt
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid StartLocationId { get; set; }
    public Location? StartLocation { get; set; }
    public Guid DestinationLocationId { get; set; }
    public Location? DestinationLocation { get; set; }
    public Guid? ScheduleId { get; set; }
    public Schedule? Schedule { get; set; }
    public Guid VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public int AvailableSeatCount { get; set; }
    public decimal Price { get; set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }
    public ELuggageSize? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }
    public bool InstantBookEnabled { get; set; }
    public bool InstantBookVerifiedOnly { get; set; }
    public bool InstantBookExcludeRecentNoShows { get; set; }
    public decimal? InstantBookMinRating { get; set; }

    public ICollection<Transport>? Transports { get; set; }
    public ICollection<TransportOfferStop>? StopLocations { get; set; }
}