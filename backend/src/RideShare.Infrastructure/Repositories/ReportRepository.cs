using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Moderation;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class ReportRepository : IReportRepository
{
    private readonly AppDbContext _dbContext;

    public ReportRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<ReportModel>> GetAllAsync(
        EReportStatus? status,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.Reports
            .AsNoTracking()
            .Where(r => !r.IsDeleted);

        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        return await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Take(limit)
            .Select(r => new ReportModel
            {
                Id = r.Id,
                ReporterId = r.ReporterId,
                ReporterName = r.Reporter != null
                    ? (r.Reporter.FirstName + " " + r.Reporter.LastName).Trim()
                    : string.Empty,
                TargetUserId = r.TargetUserId,
                TargetUserName = r.TargetUser != null
                    ? (r.TargetUser.FirstName + " " + r.TargetUser.LastName).Trim()
                    : null,
                TargetAdId = r.TargetAdId,
                TargetAdType = r.TargetAdType,
                Reason = r.Reason,
                Status = r.Status.ToString(),
                ResolutionNote = r.ResolutionNote,
                ResolvedAt = r.ResolvedAt,
                CreatedAt = r.CreatedAt
            })
            .ToListAsync(cancellationToken);
    }

    public Task<Report?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Reports
            .FirstOrDefaultAsync(r => !r.IsDeleted && r.Id == id, cancellationToken);
    }

    public Task<ReportModel?> GetDtoByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Reports
            .AsNoTracking()
            .Where(r => !r.IsDeleted && r.Id == id)
            .Select(r => new ReportModel
            {
                Id = r.Id,
                ReporterId = r.ReporterId,
                ReporterName = r.Reporter != null
                    ? (r.Reporter.FirstName + " " + r.Reporter.LastName).Trim()
                    : string.Empty,
                TargetUserId = r.TargetUserId,
                TargetUserName = r.TargetUser != null
                    ? (r.TargetUser.FirstName + " " + r.TargetUser.LastName).Trim()
                    : null,
                TargetAdId = r.TargetAdId,
                TargetAdType = r.TargetAdType,
                Reason = r.Reason,
                Status = r.Status.ToString(),
                ResolutionNote = r.ResolutionNote,
                ResolvedAt = r.ResolvedAt,
                CreatedAt = r.CreatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AdminUserModel>> GetUsersAsync(
        string? search,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var query = _dbContext.Users
            .AsNoTracking()
            .Where(u => !u.IsDeleted);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
#pragma warning disable CA1304, CA1311, CA1862
            query = query.Where(u =>
                u.FirstName.ToLower().Contains(term)
                || u.LastName.ToLower().Contains(term)
                || (u.Email != null && u.Email.ToLower().Contains(term)));
#pragma warning restore CA1304, CA1311, CA1862
        }

        return await query
            .OrderByDescending(u => u.CreatedAt)
            .Take(limit)
            .Select(u => new AdminUserModel
            {
                Id = u.Id,
                FirstName = u.FirstName,
                LastName = u.LastName,
                Email = u.Email ?? string.Empty,
                PhoneNumber = u.PhoneNumber,
                IsLockedOut = u.LockoutEnabled && u.LockoutEnd.HasValue && u.LockoutEnd.Value > now,
                IsAdmin = u.UserRoles != null && u.UserRoles.Any(ur => ur.Role != null && ur.Role.Name == "Admin"),
                NoShowCount = _dbContext.Transports.Count(t =>
                    !t.IsDeleted
                    && t.Status == ETransportStatus.NoShow
                    && t.NoShowReportedByUserId != null
                    && t.NoShowReportedByUserId != u.Id
                    && t.TransportNeed != null && !t.TransportNeed.IsDeleted
                    && t.TransportOffer != null && !t.TransportOffer.IsDeleted
                    && (t.TransportNeed.UserId == u.Id || t.TransportOffer.UserId == u.Id)),
                CreatedAt = u.CreatedAt
            })
            .ToListAsync(cancellationToken);
    }

    public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => !u.IsDeleted && u.Id == userId, cancellationToken);
    }

    public Report Add(Report report) => _dbContext.Reports.Add(report).Entity;
}