namespace RideShare.Application.DTOs.Transport;

public class UpdateTransportRequest
{
    public int PersonCount { get; set; } = 1;
    public decimal? Price { get; set; }
    public string? Description { get; set; }
}