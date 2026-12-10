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

    Task<IReadOnlyList<ReportModel>> GetReportsAsync(
        string? status = null,
        int limit = 50,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ReportModel>> ResolveReportAsync(
        Guid reportId,
        ResolveReportRequest request,
        Guid adminUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<bool>> HideAdAsync(
        string adType,
        Guid adId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdminUserModel>> GetUsersAsync(
        string? search = null,
        int limit = 50,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<AdminUserModel>> ExecuteLockUserAsync(
        Guid targetUserId,
        Func<CancellationToken, Task<ServiceResult<AdminUserModel>>> lockIdentityAsync,
        CancellationToken cancellationToken = default);
}