using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface IRideLifecycleService
{
    Task<ServiceResult<TransportMatchModel>> AcceptAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> DeclineAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> CancelAsync(
        Guid transportId,
        CancelTransportRequest? request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> CompleteAsync(
        Guid transportId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> ReportNoShowAsync(
        Guid transportId,
        ReportNoShowRequest? request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> DisputeNoShowAsync(
        Guid transportId,
        DisputeNoShowRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<TransportMatchModel>> CheckInAsync(
        Guid transportId,
        CheckInTransportRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);
}