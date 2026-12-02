namespace RideShare.Application.DTOs.TransportNeed;

public class TransportNeedModel : CreateUpdateTransportNeedModel
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
}