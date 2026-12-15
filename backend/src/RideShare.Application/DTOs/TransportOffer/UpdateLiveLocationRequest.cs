namespace RideShare.Application.DTOs.TransportOffer;

public class UpdateLiveLocationRequest
{
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? Heading { get; set; }
}