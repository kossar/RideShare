using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Interfaces;

public interface IAccountDataExportRepository
{
    Task<AccountDataExportModel?> GetUserDataExportAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}