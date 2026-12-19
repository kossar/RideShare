namespace RideShare.Application.DTOs.TransportOffer;

public class JoinOfferWaitlistRequest
{
    public int RequestedSeats { get; set; } = 1;
    public Guid? PickupStopId { get; set; }
    public Guid? DropoffStopId { get; set; }
}