using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportOffer;

namespace RideShare.Application.Services;

public interface ITransportOfferService
{
    Task<PagedResult<TransportAdListModel>> GetPublicAdsAsync(Guid? viewerUserId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, AdFilterParams? filter = null, CancellationToken cancellationToken = default);
    Task<PagedResult<TransportAdListModel>> GetUserAdsAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, string? status = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<TransportOfferModel>> GetByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default);
    Task<TransportOfferModel?> CreateAsync(CreateUpdateTransportOfferModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<TransportOfferModel>> CreateResultAsync(CreateUpdateTransportOfferModel model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult<TransportOfferModel>> CloneAsync(Guid id, CloneTransportAdRequest request, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> UpdateAsync(Guid id, UpdateTransportOfferRequest model, Guid userId, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        DeleteAsync(id, userId, request: null, cancellationToken);
    Task<ServiceResult> DeleteAsync(Guid id, Guid userId, CancelTransportRequest? request, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteScheduleAsync(Guid scheduleId, Guid userId, CancellationToken cancellationToken = default) =>
        DeleteScheduleAsync(scheduleId, userId, request: null, cancellationToken);
    Task<ServiceResult> DeleteScheduleAsync(Guid scheduleId, Guid userId, CancelTransportRequest? request, CancellationToken cancellationToken = default);
    Task<ServiceResult<LiveLocationModel>> UpdateLiveLocationAsync(
        Guid id,
        UpdateLiveLocationRequest request,
        Guid actingUserId,
        CancellationToken cancellationToken = default);
    Task<ServiceResult> StopLiveLocationAsync(
        Guid id,
        Guid actingUserId,
        CancellationToken cancellationToken = default);
    Task<ServiceResult<OfferWaitlistEntryModel>> JoinWaitlistAsync(
        Guid offerId,
        JoinOfferWaitlistRequest? request,
        Guid userId,
        CancellationToken cancellationToken = default);
    Task<ServiceResult> LeaveWaitlistAsync(
        Guid offerId,
        Guid userId,
        CancellationToken cancellationToken = default);
}