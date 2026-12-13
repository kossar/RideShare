using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;

namespace RideShare.Application.Services;

public interface IDeviceService
{
    Task<PagedResult<UserDeviceModel>> GetForUserAsync(
        Guid actingUserId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<UserDeviceModel> RegisterAsync(
        Guid actingUserId,
        RegisterDeviceRequest request,
        Guid? sessionFamilyId = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> UnregisterByIdAsync(
        Guid deviceId,
        Guid actingUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> UnregisterByTokenAsync(
        string pushToken,
        Guid actingUserId,
        CancellationToken cancellationToken = default);
}