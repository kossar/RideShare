using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Faq;

namespace RideShare.Application.Services;

public interface IFaqService
{
    Task<IReadOnlyList<FaqItemModel>> GetAllAsync(string? search = null, CancellationToken cancellationToken = default);
    Task<ServiceResult<FaqItemModel>> CreateAsync(CreateUpdateFaqRequest request, Guid adminUserId, CancellationToken cancellationToken = default);
    Task<ServiceResult<FaqItemModel>> UpdateAsync(Guid id, CreateUpdateFaqRequest request, CancellationToken cancellationToken = default);
    Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}