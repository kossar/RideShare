using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Common;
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

    public async Task<PagedResult<ReportModel>> GetAllAsync(
        EReportStatus? status,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        EReportCategory? category = null,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);

        var query = _dbContext.Reports
            .AsNoTracking()
            .Where(r => !r.IsDeleted);

        if (status.HasValue)
        {
            query = query.Where(r => r.Status == status.Value);
        }

        if (category.HasValue)
        {
            query = query.Where(r => r.Category == category.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<ReportModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip(skip)
            .Take(normalizedPageSize)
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
                TargetAdType = r.TargetAdType == EReportTargetAdType.Need
                    ? "Need"
                    : r.TargetAdType == EReportTargetAdType.Offer
                        ? "Offer"
                        : null,
                TransportId = r.TransportId,
                TargetReviewId = r.TargetReviewId,
                TargetReviewRating = r.TargetReview != null ? (int?)r.TargetReview.Rating : null,
                TargetReviewComment = r.TargetReview != null ? r.TargetReview.Comment : null,
                TargetReviewIsDeleted = r.TargetReview != null && r.TargetReview.IsDeleted,
                Category = r.Category.ToString(),
                Reason = r.Reason,
                IsDisputed = r.DisputedAt != null,
                DisputeReason = r.DisputeReason,
                DisputedAt = r.DisputedAt,
                Status = r.Status.ToString(),
                ResolutionNote = r.ResolutionNote,
                ResolvedAt = r.ResolvedAt,
                CreatedAt = r.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<ReportModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public Task<Report?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return _dbContext.Reports
            .FirstOrDefaultAsync(r => !r.IsDeleted && r.Id == id, cancellationToken);
    }

    public async Task LockForUpdateAsync(Report report, CancellationToken cancellationToken = default)
    {
        if (!_dbContext.Database.IsNpgsql())
        {
            return;
        }

        await _dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Reports\" WHERE \"Id\" = {report.Id} FOR UPDATE",
            cancellationToken);

        await _dbContext.Entry(report).ReloadAsync(cancellationToken);
    }

    public Task<Report?> GetLatestNoShowReportByTransportIdAsync(Guid transportId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Reports
            .Where(r => !r.IsDeleted
                        && r.TransportId == transportId
                        && r.Category == EReportCategory.NoShow)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);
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
                TargetAdType = r.TargetAdType == EReportTargetAdType.Need
                    ? "Need"
                    : r.TargetAdType == EReportTargetAdType.Offer
                        ? "Offer"
                        : null,
                TransportId = r.TransportId,
                TargetReviewId = r.TargetReviewId,
                TargetReviewRating = r.TargetReview != null ? (int?)r.TargetReview.Rating : null,
                TargetReviewComment = r.TargetReview != null ? r.TargetReview.Comment : null,
                TargetReviewIsDeleted = r.TargetReview != null && r.TargetReview.IsDeleted,
                Category = r.Category.ToString(),
                Reason = r.Reason,
                IsDisputed = r.DisputedAt != null,
                DisputeReason = r.DisputeReason,
                DisputedAt = r.DisputedAt,
                Status = r.Status.ToString(),
                ResolutionNote = r.ResolutionNote,
                ResolvedAt = r.ResolvedAt,
                CreatedAt = r.CreatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<PagedResult<AdminUserModel>> GetUsersAsync(
        string? search,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var skip = PaginationParams.CalculateSkip(normalizedPage, normalizedPageSize);
        var now = DateTimeOffset.UtcNow;
        var utcNow = now.UtcDateTime;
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

        var totalCount = await query.CountAsync(cancellationToken);
        if (totalCount == 0 || skip >= totalCount)
        {
            return PaginationParams.EmptyResult<AdminUserModel>(normalizedPage, normalizedPageSize, totalCount);
        }

        var items = await query
            .OrderByDescending(u => u.CreatedAt)
            .ThenByDescending(u => u.Id)
            .Skip(skip)
            .Take(normalizedPageSize)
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
                    && t.TransportNeed != null
                    && t.TransportOffer != null
                    && (t.TransportNeed.UserId == u.Id || t.TransportOffer.UserId == u.Id)
                    && (t.Reports == null || !t.Reports.Any(r =>
                        !r.IsDeleted
                        && r.Category == EReportCategory.NoShow
                        && r.Status == EReportStatus.Open
                        && r.DisputedAt != null))),
                NoShowCooldownUntilUtc = u.NoShowCooldownUntilUtc != null && u.NoShowCooldownUntilUtc > utcNow
                    ? u.NoShowCooldownUntilUtc
                    : null,
                CreatedAt = u.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<AdminUserModel>
        {
            Items = items,
            Page = normalizedPage,
            PageSize = normalizedPageSize,
            TotalCount = totalCount
        };
    }

    public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return _dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => !u.IsDeleted && u.Id == userId, cancellationToken);
    }

    public Report Add(Report report) => _dbContext.Reports.Add(report).Entity;
}