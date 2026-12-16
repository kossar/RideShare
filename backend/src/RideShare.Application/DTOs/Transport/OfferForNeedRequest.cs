using RideShare.Application.DTOs.Vehicle;

namespace RideShare.Application.DTOs.Transport;

public class OfferForNeedRequest
{
    public Guid? ExistingOfferId { get; set; }
    public Guid? PickupStopId { get; set; }
    public Guid? DropoffStopId { get; set; }
    public Guid? VehicleId { get; set; }
    public CreateUpdateVehicleModel? Vehicle { get; set; }
    public bool? SaveVehicleToProfile { get; set; }
    public int? AvailableSeatCount { get; set; }
    public decimal? Price { get; set; }
    public string? Description { get; set; }
}