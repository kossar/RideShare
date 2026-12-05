using RideShare.Application.DTOs.Location;

namespace RideShare.Application.Interfaces;

public interface IGeocodingService
{
    Task<IReadOnlyList<GeocodeSuggestionModel>> SearchAsync(
        string query,
        int limit = 5,
        CancellationToken cancellationToken = default);
}