using RideShare.Application.DTOs.Vehicle;

namespace RideShare.Application.DTOs.Transport;

public class OfferForNeedRequest
{
    public CreateUpdateVehicleModel Vehicle { get; set; } = default!;
    public int AvailableSeatCount { get; set; }
    public decimal Price { get; set; }
    public string? Description { get; set; }
}