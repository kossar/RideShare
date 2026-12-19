namespace RideShare.Application.DTOs.TransportOffer;

public class OfferWaitlistEntryModel
{
    public Guid Id { get; set; }
    public Guid TransportOfferId { get; set; }
    public Guid UserId { get; set; }
    public int RequestedSeats { get; set; }
    public Guid? PickupStopId { get; set; }
    public Guid? DropoffStopId { get; set; }
    public DateTime CreatedAt { get; set; }
}