namespace RideShare.Application.DTOs.Transport;

public class RequestForOfferRequest
{
    public int PersonCount { get; set; } = 1;
    public decimal? Price { get; set; }
    public string? Description { get; set; }
    public Guid? PickupStopId { get; set; }
    public Guid? DropoffStopId { get; set; }
}