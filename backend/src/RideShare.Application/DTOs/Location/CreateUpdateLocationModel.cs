using RideShare.Application.DTOs.Common;

namespace RideShare.Application.DTOs.Location;

public class CreateUpdateLocationModel : IHasOptionalId
{
    public Guid? Id { get; set; }
    public string Country { get; set; } = default!;
    public string? Province { get; set; }
    public string City { get; set; } = default!;
    public string Address { get; set; } = default!;
    public string? Description { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}