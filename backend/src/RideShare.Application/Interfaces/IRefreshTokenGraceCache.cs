namespace RideShare.Application.Interfaces;

public sealed record RefreshTokenGraceEntry(
    Guid UserId,
    Guid FamilyId,
    string ReplacedByTokenHash,
    string NewRawToken,
    string? IdempotencyKey,
    DateTime ExpiresAtUtc);

/// <summary>
/// Ephemeral replay cache for recently rotated refresh tokens within the configured grace window.
/// </summary>
public interface IRefreshTokenGraceCache
{
    bool TryGet(string tokenHash, out RefreshTokenGraceEntry? entry);
    void Store(string tokenHash, RefreshTokenGraceEntry entry, TimeSpan ttl);
    void Remove(string tokenHash);
}