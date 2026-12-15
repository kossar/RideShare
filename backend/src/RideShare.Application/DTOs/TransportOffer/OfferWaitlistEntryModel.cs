namespace RideShare.Application.DTOs.TransportOffer;

public class OfferWaitlistEntryModel
{
    public Guid Id { get; set; }
    public Guid TransportOfferId { get; set; }
    public Guid UserId { get; set; }
    public int RequestedSeats { get; set; }
    public DateTime CreatedAt { get; set; }
}