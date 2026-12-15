using RideShare.Domain.Common;
using RideShare.Domain.Enums;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class TransportNeed : DomainEntity, IRidePreferences, IUserOwned, IHasStartAt
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Guid StartLocationId { get; set; }
    public Location? StartLocation { get; set; }
    public Guid DestinationLocationId { get; set; }
    public Location? DestinationLocation { get; set; }
    public Guid? ScheduleId { get; set; }
    public Schedule? Schedule { get; set; }
    public int PersonCount { get; set; }
    public decimal Price { get; set; }
    public bool IsAd { get; set; }
    public string? Description { get; set; }
    public DateTime StartAt { get; set; }
    public ELuggageSize? LuggageSize { get; set; }
    public bool? PetsAllowed { get; set; }
    public bool? SmokingAllowed { get; set; }
    public bool? FlexiblePickup { get; set; }

    public ICollection<Transport>? Transports { get; set; }

    public TransportNeed CloneAsActiveAd(
        Guid ownerUserId,
        DateTime startAtUtc,
        Guid startLocationId,
        Location? startLocation,
        Guid destinationLocationId,
        Location? destinationLocation) => new()
        {
            UserId = ownerUserId,
            StartLocationId = startLocationId,
            StartLocation = startLocation,
            DestinationLocationId = destinationLocationId,
            DestinationLocation = destinationLocation,
            ScheduleId = null,
            PersonCount = PersonCount,
            Price = Price,
            IsAd = true,
            Description = Description,
            StartAt = DateTime.SpecifyKind(startAtUtc, DateTimeKind.Utc),
            LuggageSize = LuggageSize,
            PetsAllowed = PetsAllowed,
            SmokingAllowed = SmokingAllowed,
            FlexiblePickup = FlexiblePickup
        };
}