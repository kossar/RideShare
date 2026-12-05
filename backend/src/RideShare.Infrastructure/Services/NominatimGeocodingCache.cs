using Microsoft.Extensions.Caching.Memory;
using RideShare.Application.DTOs.Location;

namespace RideShare.Infrastructure.Services;

public sealed class NominatimGeocodingCache : IDisposable
{
    public const long MaxEntries = 1000;
    private readonly MemoryCache _cache;
    private readonly SemaphoreSlim _throttle = new(1, 1);
    private DateTimeOffset _lastUpstreamRequestUtc = DateTimeOffset.MinValue;
    private readonly TimeSpan _minUpstreamInterval;

    public NominatimGeocodingCache(TimeSpan? minUpstreamInterval = null)
    {
        _cache = new MemoryCache(new MemoryCacheOptions
        {
            SizeLimit = MaxEntries
        });
        _minUpstreamInterval = minUpstreamInterval ?? TimeSpan.FromMilliseconds(1050);
    }

    public bool TryGet(string key, out IReadOnlyList<GeocodeSuggestionModel>? value)
    {
        return _cache.TryGetValue(key, out value);
    }

    public void Set(string key, IReadOnlyList<GeocodeSuggestionModel> value, TimeSpan ttl)
    {
        using var entry = _cache.CreateEntry(key);
        entry.SetSize(1);
        entry.SetAbsoluteExpiration(ttl);
        entry.Value = value;
    }

    public async Task WaitForUpstreamSlotAsync(CancellationToken cancellationToken)
    {
        if (_minUpstreamInterval <= TimeSpan.Zero)
        {
            return;
        }

        await _throttle.WaitAsync(cancellationToken);
        try
        {
            var elapsed = DateTimeOffset.UtcNow - _lastUpstreamRequestUtc;
            if (elapsed < _minUpstreamInterval)
            {
                await Task.Delay(_minUpstreamInterval - elapsed, cancellationToken);
            }

            _lastUpstreamRequestUtc = DateTimeOffset.UtcNow;
        }
        finally
        {
            _throttle.Release();
        }
    }

    public void Dispose()
    {
        _cache.Dispose();
        _throttle.Dispose();
    }
}