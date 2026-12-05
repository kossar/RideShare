namespace RideShare.Application.DTOs.Location;

public class GeocodeSuggestionModel
{
    public string DisplayName { get; set; } = default!;
    public string Country { get; set; } = default!;
    public string? Province { get; set; }
    public string City { get; set; } = default!;
    public string Address { get; set; } = default!;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}