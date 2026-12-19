using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class OfferWaitlistEntry : DomainEntity
{
    public const int MinRequestedSeats = 1;
    public const int MaxRequestedSeats = 50;

    public Guid TransportOfferId { get; private set; }
    public TransportOffer? TransportOffer { get; set; }

    public Guid UserId { get; private set; }
    public User? User { get; set; }

    public int RequestedSeats { get; private set; } = MinRequestedSeats;
    public Guid? PickupStopId { get; private set; }
    public TransportOfferStop? PickupStop { get; set; }

    public Guid? DropoffStopId { get; private set; }
    public TransportOfferStop? DropoffStop { get; set; }

    public DateTime? NotifiedAt { get; private set; }

    private OfferWaitlistEntry()
    {
    }

    public static OfferWaitlistEntry Create(
        Guid transportOfferId,
        Guid userId,
        int requestedSeats,
        Guid? pickupStopId = null,
        Guid? dropoffStopId = null)
    {
        if (transportOfferId == Guid.Empty)
        {
            throw new ArgumentException("TransportOfferId is required.", nameof(transportOfferId));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId is required.", nameof(userId));
        }

        if (requestedSeats is < MinRequestedSeats or > MaxRequestedSeats)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedSeats),
                requestedSeats,
                $"RequestedSeats must be between {MinRequestedSeats} and {MaxRequestedSeats}.");
        }

        if (pickupStopId == Guid.Empty)
        {
            throw new ArgumentException("PickupStopId cannot be empty.", nameof(pickupStopId));
        }

        if (dropoffStopId == Guid.Empty)
        {
            throw new ArgumentException("DropoffStopId cannot be empty.", nameof(dropoffStopId));
        }

        if (pickupStopId.HasValue && dropoffStopId.HasValue && pickupStopId.Value == dropoffStopId.Value)
        {
            throw new ArgumentException("PickupStopId and DropoffStopId cannot be the same stop.", nameof(dropoffStopId));
        }

        return new OfferWaitlistEntry
        {
            TransportOfferId = transportOfferId,
            UserId = userId,
            RequestedSeats = requestedSeats,
            PickupStopId = pickupStopId,
            DropoffStopId = dropoffStopId
        };
    }

    public void MarkNotified(DateTime utcNow)
    {
        if (NotifiedAt.HasValue)
        {
            return;
        }

        NotifiedAt = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }
}