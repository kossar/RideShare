namespace RideShare.Application.DTOs.Moderation;

public class AdminUserModel
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = default!;
    public string LastName { get; set; } = default!;
    public string Email { get; set; } = default!;
    public string? PhoneNumber { get; set; }
    public bool IsLockedOut { get; set; }
    public bool IsAdmin { get; set; }
    public int NoShowCount { get; set; }
    public DateTime? NoShowCooldownUntilUtc { get; set; }
    public DateTime CreatedAt { get; set; }
}