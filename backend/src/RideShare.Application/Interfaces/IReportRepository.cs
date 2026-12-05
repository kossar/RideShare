using RideShare.Application.DTOs.Moderation;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Interfaces;

public interface IReportRepository
{
    Task<IReadOnlyList<ReportModel>> GetAllAsync(
        EReportStatus? status,
        int limit,
        CancellationToken cancellationToken = default);

    Task<Report?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ReportModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdminUserModel>> GetUsersAsync(
        string? search,
        int limit,
        CancellationToken cancellationToken = default);
    Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default);
    Report Add(Report report);
}