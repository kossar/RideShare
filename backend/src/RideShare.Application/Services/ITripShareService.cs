using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface ITripShareService
{
    Task<ServiceResult<CalendarExportFile>> GetCalendarExportAsync(
        Guid transportId,
        Guid actingUserId,
        string frontendBaseUrl,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TripShareLinkModel>> CreateOrGetShareLinkAsync(
        Guid transportId,
        Guid actingUserId,
        string frontendBaseUrl,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<bool>> RevokeShareLinkAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<PublicTripShareModel>> GetPublicTripShareAsync(
        string token,
        CancellationToken cancellationToken = default);
}