using RideShare.Application.DTOs.Common;

namespace RideShare.Application.DTOs.Vehicle;

public interface IVehicleRequest
{
    string? Make { get; }
    string? Model { get; }
    string? Color { get; }
    int? DefaultSeatCount { get; }
    string Number { get; }
}

public class UpdateVehicleRequest : IVehicleRequest, IHasOptionalId
{
    public Guid? Id { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public string? Color { get; set; }
    public int? DefaultSeatCount { get; set; }
    public string Number { get; set; } = default!;
}