using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Moderation;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Interfaces;

public interface IReportRepository
{
    Task<PagedResult<ReportModel>> GetAllAsync(
        EReportStatus? status,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        EReportCategory? category = null,
        CancellationToken cancellationToken = default);

    Task<Report?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task LockForUpdateAsync(Report report, CancellationToken cancellationToken = default);
    Task<Report?> GetLatestNoShowReportByTransportIdAsync(Guid transportId, CancellationToken cancellationToken = default) =>
        Task.FromResult<Report?>(null);
    Task<ReportModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<PagedResult<AdminUserModel>> GetUsersAsync(
        string? search,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default);
    Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default);
    Report Add(Report report);
}