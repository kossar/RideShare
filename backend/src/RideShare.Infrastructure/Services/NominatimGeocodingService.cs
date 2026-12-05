using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RideShare.Application.DTOs.Location;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public class NominatimGeocodingService : IGeocodingService
{
    public const string DefaultBaseUrl = "https://nominatim.openstreetmap.org/";
    public const string DefaultUserAgent = "RideShare/1.0 (https://github.com/kossar/RideShare; rideshare@info.ee)";

    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(24);
    private static readonly TimeSpan EmptyCacheDuration = TimeSpan.FromMinutes(15);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _httpClient;
    private readonly NominatimGeocodingCache _cache;
    private readonly ILogger<NominatimGeocodingService> _logger;

    public NominatimGeocodingService(
        HttpClient httpClient,
        NominatimGeocodingCache cache,
        ILogger<NominatimGeocodingService> logger)
    {
        _httpClient = httpClient;
        _cache = cache;
        _logger = logger;
    }

    public async Task<IReadOnlyList<GeocodeSuggestionModel>> SearchAsync(
        string query,
        int limit = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<GeocodeSuggestionModel>();
        }

        var trimmed = query.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 200)
        {
            return Array.Empty<GeocodeSuggestionModel>();
        }

        var clampedLimit = Math.Clamp(limit, 1, 10);
        var cacheKey = $"geocode:v1:{clampedLimit}:{trimmed.ToLowerInvariant()}";

        if (_cache.TryGet(cacheKey, out var cached) && cached != null)
        {
            return cached;
        }

        try
        {
            await _cache.WaitForUpstreamSlotAsync(cancellationToken);

            // Re-check cache after waiting for throttle slot in case another request populated it
            if (_cache.TryGet(cacheKey, out cached) && cached != null)
            {
                return cached;
            }

            var requestUri = new Uri(
                $"search?format=jsonv2&addressdetails=1&limit={clampedLimit.ToString(CultureInfo.InvariantCulture)}&q={Uri.EscapeDataString(trimmed)}",
                UriKind.Relative);

            using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Geocoding upstream returned status {StatusCode} for query length {Length}.", (int)response.StatusCode, trimmed.Length);
                return Array.Empty<GeocodeSuggestionModel>();
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var rawItems = await JsonSerializer.DeserializeAsync<List<NominatimResult>>(stream, JsonOptions, cancellationToken);
            if (rawItems == null || rawItems.Count == 0)
            {
                var empty = Array.Empty<GeocodeSuggestionModel>();
                _cache.Set(cacheKey, empty, EmptyCacheDuration);
                return empty;
            }

            var results = new List<GeocodeSuggestionModel>(rawItems.Count);
            foreach (var item in rawItems)
            {
                if (!double.TryParse(item.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                    || !double.TryParse(item.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
                    || !double.IsFinite(lat)
                    || !double.IsFinite(lon)
                    || lat is < -90.0 or > 90.0
                    || lon is < -180.0 or > 180.0)
                {
                    continue;
                }

                var addr = item.Address;
                var country = addr?.Country ?? string.Empty;
                var province = addr?.County ?? addr?.State;
                var city = addr?.City ?? addr?.Town ?? addr?.Village ?? addr?.Municipality ?? addr?.Suburb ?? string.Empty;

                var streetParts = new[] { addr?.Road, addr?.HouseNumber }
                    .Where(s => !string.IsNullOrWhiteSpace(s));
                var street = string.Join(" ", streetParts);
                var fallbackAddress = !string.IsNullOrWhiteSpace(street)
                    ? street
                    : (!string.IsNullOrWhiteSpace(item.Name)
                        ? item.Name!
                        : (item.DisplayName?.Split(',')[0].Trim() ?? city));

                results.Add(new GeocodeSuggestionModel
                {
                    DisplayName = item.DisplayName ?? fallbackAddress,
                    Country = country,
                    Province = province,
                    City = string.IsNullOrWhiteSpace(city) ? fallbackAddress : city,
                    Address = fallbackAddress,
                    Latitude = lat,
                    Longitude = lon
                });
            }

            _cache.Set(cacheKey, results, CacheDuration);
            return results;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning(ex, "Geocoding lookup failed or timed out; returning empty fallback.");
            return Array.Empty<GeocodeSuggestionModel>();
        }
    }

    private sealed class NominatimResult
    {
        [JsonPropertyName("display_name")]
        public string? DisplayName { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("lat")]
        public string? Lat { get; set; }

        [JsonPropertyName("lon")]
        public string? Lon { get; set; }

        [JsonPropertyName("address")]
        public NominatimAddress? Address { get; set; }
    }

    private sealed class NominatimAddress
    {
        [JsonPropertyName("country")]
        public string? Country { get; set; }

        [JsonPropertyName("state")]
        public string? State { get; set; }

        [JsonPropertyName("county")]
        public string? County { get; set; }

        [JsonPropertyName("city")]
        public string? City { get; set; }

        [JsonPropertyName("town")]
        public string? Town { get; set; }

        [JsonPropertyName("village")]
        public string? Village { get; set; }

        [JsonPropertyName("municipality")]
        public string? Municipality { get; set; }

        [JsonPropertyName("suburb")]
        public string? Suburb { get; set; }

        [JsonPropertyName("road")]
        public string? Road { get; set; }

        [JsonPropertyName("house_number")]
        public string? HouseNumber { get; set; }
    }
}