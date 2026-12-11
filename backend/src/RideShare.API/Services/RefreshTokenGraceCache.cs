using Microsoft.Extensions.Caching.Memory;

namespace RideShare.API.Services;

internal sealed class RefreshTokenGraceCache : IDisposable
{
    public const long MaxEntries = 10_000;
    private readonly MemoryCache _cache = new(new MemoryCacheOptions
    {
        SizeLimit = MaxEntries
    });

    public bool TryGet(string tokenHash, out RefreshTokenGraceEntry? entry) =>
        _cache.TryGetValue(tokenHash, out entry);

    public void Set(string tokenHash, RefreshTokenGraceEntry entry, TimeSpan ttl)
    {
        if (ttl <= TimeSpan.Zero)
        {
            return;
        }

        using var cacheEntry = _cache.CreateEntry(tokenHash);
        cacheEntry.SetSize(1);
        cacheEntry.SetAbsoluteExpiration(ttl);
        cacheEntry.Value = entry;
    }

    public void Remove(string tokenHash) => _cache.Remove(tokenHash);

    public void Dispose() => _cache.Dispose();
}

internal sealed record RefreshTokenGraceEntry(
    Guid UserId,
    Guid FamilyId,
    string ReplacedByTokenHash,
    string NewRawToken,
    string? IdempotencyKey,
    DateTime ExpiresAtUtc);