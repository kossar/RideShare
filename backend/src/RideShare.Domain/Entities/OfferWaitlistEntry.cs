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
    public DateTime? NotifiedAt { get; private set; }

    private OfferWaitlistEntry()
    {
    }

    public static OfferWaitlistEntry Create(Guid transportOfferId, Guid userId, int requestedSeats)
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

        return new OfferWaitlistEntry
        {
            TransportOfferId = transportOfferId,
            UserId = userId,
            RequestedSeats = requestedSeats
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