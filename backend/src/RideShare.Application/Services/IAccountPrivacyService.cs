using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;

namespace RideShare.Application.Services;

public interface IAccountPrivacyService
{
    Task<ServiceResult<AccountDataExportModel>> ExportDataAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> DeleteProfileAsync(
        Guid userId,
        CancellationToken cancellationToken = default);
}