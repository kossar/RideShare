namespace RideShare.Application.DTOs.Vehicle;

public class CreateUpdateVehicleModel : IVehicleRequest
{
    public Guid? Id { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string? Color { get; set; }
    public int? DefaultSeatCount { get; set; }
    public string Number { get; set; } = default!;
}