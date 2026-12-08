namespace RideShare.Application.DTOs.Identity;

public class SessionModel
{
    public Guid Id { get; set; }
    public string DeviceName { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool IsCurrent { get; set; }
}