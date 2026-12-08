using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class RefreshToken : DomainEntity
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public Guid FamilyId { get; set; }
    public string TokenHash { get; set; } = default!;
    public string? DeviceName { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? ReplacedByTokenHash { get; set; }
}