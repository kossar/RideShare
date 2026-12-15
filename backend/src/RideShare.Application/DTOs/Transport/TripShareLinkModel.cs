namespace RideShare.Application.DTOs.Transport;

public class TripShareLinkModel
{
    public string Token { get; set; } = default!;
    public string SharePath { get; set; } = default!;
    public string ShareUrl { get; set; } = default!;
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}