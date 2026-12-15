using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public sealed record AlertMatchOccurrence(Guid AdId, DateTime StartAtUtc);

public sealed record AlertMatchContext(
    EAlertAdType AdType,
    Guid PosterUserId,
    string OriginCity,
    string DestinationCity,
    decimal Price,
    int SeatOrPersonCount,
    IReadOnlyList<AlertMatchOccurrence> Occurrences,
    ELuggageSize? LuggageSize = null,
    bool? PetsAllowed = null,
    bool? SmokingAllowed = null,
    bool? FlexiblePickup = null,
    double? OriginLatitude = null,
    double? OriginLongitude = null,
    double? DestinationLatitude = null,
    double? DestinationLongitude = null,
    IReadOnlyList<RouteStopInfo>? StopLocations = null);

public interface ISavedAlertService
{
    Task<PagedResult<SavedAlertModel>> GetAllByUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<SavedAlertModel>> GetByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<SavedAlertModel>> CreateAsync(
        CreateSavedAlertRequest request,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<SavedAlertModel>> UpdateAsync(
        Guid id,
        UpdateSavedAlertRequest request,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<SavedAlertModel>> SetActiveAsync(
        Guid id,
        bool isActive,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<PagedResult<TransportAdListModel>>> GetMatchesAsync(
        Guid id,
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> DeleteAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task NotifyMatchingAlertsAsync(
        AlertMatchContext context,
        CancellationToken cancellationToken = default);
}