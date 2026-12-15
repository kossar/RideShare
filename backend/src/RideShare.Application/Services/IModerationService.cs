using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.DTOs.Transport;

namespace RideShare.Application.Services;

public interface IModerationService
{
    Task<ServiceResult<ReportModel>> CreateReportAsync(
        CreateReportRequest request,
        Guid reporterUserId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ReportModel>> GetReportsAsync(
        string? status = null,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        string? category = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ReportModel>> ResolveReportAsync(
        Guid reportId,
        ResolveReportRequest request,
        Guid adminUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> HideAdAsync(
        string adType,
        Guid adId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> DeleteReviewAsync(
        Guid reviewId,
        Guid? actingAdminUserId = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<AdminUserModel>> ClearNoShowCooldownAsync(
        Guid targetUserId,
        Guid? actingAdminUserId = null,
        CancellationToken cancellationToken = default);

    Task<PagedResult<AdminUserModel>> GetUsersAsync(
        string? search = null,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<AdminUserModel>> LockUserAsync(
        Guid targetUserId,
        Guid actingAdminUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<AdminUserModel>> UnlockUserAsync(
        Guid targetUserId,
        Guid actingAdminUserId,
        CancellationToken cancellationToken = default);
}