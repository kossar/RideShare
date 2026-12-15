using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;

namespace RideShare.Application.Services;

public interface ITransportNeedService
{
    Task<PagedResult<TransportAdListModel>> GetPublicAdsAsync(Guid? viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default);
    Task<PagedResult<TransportAdListModel>> GetUserAdsAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, string? status = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<TransportNeedModel>> GetByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default);
    Task<TransportNeedModel?> CreateAsync(CreateUpdateTransportNeedModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<TransportNeedModel>> CreateResultAsync(CreateUpdateTransportNeedModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<TransportNeedModel>> CloneAsync(Guid id, CloneTransportAdRequest request, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> UpdateAsync(Guid id, UpdateTransportNeedRequest model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        DeleteAsync(id, userId, request: null, cancellationToken);
    Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancelTransportRequest? request, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteScheduleAsync(Guid scheduleId, Guid userId, CancellationToken cancellationToken = default) =>
        DeleteScheduleAsync(scheduleId, userId, request: null, cancellationToken);
    Task<ServiceResult> DeleteScheduleAsync(Guid scheduleId, Guid userId, CancelTransportRequest? request, CancellationToken cancellationToken = default);
}