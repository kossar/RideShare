namespace RideShare.Application.DTOs.TransportOffer;

public class TransportOfferModel : CreateUpdateTransportOfferModel
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
}