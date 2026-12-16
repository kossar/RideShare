using RideShare.Domain.Common;
using RideShare.Domain.Identity;

namespace RideShare.Domain.Entities;

public class RefreshToken : DomainEntity
{
    public Guid UserId { get; private set; }
    public User? User { get; set; }

    public Guid FamilyId { get; private set; }
    public string TokenHash { get; private set; } = default!;
    public string? DeviceName { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    public string? ReplacedByTokenHash { get; private set; }

    private RefreshToken()
    {
    }

    public RefreshToken(
        Guid id,
        Guid userId,
        Guid familyId,
        string tokenHash,
        DateTime expiresAtUtc,
        string? deviceName = null)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Id cannot be empty.", nameof(id));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        if (familyId == Guid.Empty)
        {
            throw new ArgumentException("FamilyId cannot be empty.", nameof(familyId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);

        Id = id;
        UserId = userId;
        FamilyId = familyId;
        TokenHash = tokenHash.Trim();
        DeviceName = string.IsNullOrWhiteSpace(deviceName) ? null : deviceName.Trim();
        ExpiresAt = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc);
    }

    public static RefreshToken Create(
        Guid id,
        Guid userId,
        Guid familyId,
        string tokenHash,
        DateTime expiresAtUtc,
        string? deviceName = null) =>
        new(id, userId, familyId, tokenHash, expiresAtUtc, deviceName);

    public void Revoke(DateTime utcNow, string? replacedByHash = null)
    {
        if (replacedByHash != null && string.IsNullOrWhiteSpace(replacedByHash))
        {
            throw new ArgumentException("ReplacedByTokenHash cannot be empty or whitespace.", nameof(replacedByHash));
        }

        if (RevokedAt.HasValue)
        {
            throw new InvalidOperationException("Refresh token has already been revoked.");
        }

        RevokedAt = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        ReplacedByTokenHash = replacedByHash?.Trim();
    }
}