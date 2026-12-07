using RideShare.Application.DTOs.Alert;
using RideShare.Application.DTOs.Common;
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
    IReadOnlyList<AlertMatchOccurrence> Occurrences);

public interface ISavedAlertService
{
    Task<PagedResult<SavedAlertModel>> GetAllByUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<SavedAlertModel?> GetByIdAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<SavedAlertModel>> CreateAsync(
        CreateSavedAlertRequest request,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task NotifyMatchingAlertsAsync(
        AlertMatchContext context,
        CancellationToken cancellationToken = default);
}