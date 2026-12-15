using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Faq;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;

namespace RideShare.Application.Services;

public class FaqService : IFaqService
{
    private readonly IUnitOfWork _unitOfWork;

    public FaqService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public Task<IReadOnlyList<FaqItemModel>> GetAllAsync(string? search = null, CancellationToken cancellationToken = default)
    {
        return _unitOfWork.Faqs.GetAllAsync(search, cancellationToken);
    }

    public async Task<ServiceResult<FaqItemModel>> CreateAsync(CreateUpdateFaqRequest request, Guid adminUserId, CancellationToken cancellationToken = default)
    {
        var entity = new QuestionAnswer
        {
            UserId = adminUserId,
            Question = request.Question.Trim(),
            Answer = request.Answer.Trim()
        };

        var added = _unitOfWork.Faqs.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult.Ok(MapToDto(added));
    }

    public async Task<ServiceResult<FaqItemModel>> UpdateAsync(Guid id, CreateUpdateFaqRequest request, CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.Faqs.GetByIdAsync(id, cancellationToken);
        if (existing == null)
        {
            return ServiceResult.NotFound<FaqItemModel>("FAQ entry not found.");
        }

        existing.Question = request.Question.Trim();
        existing.Answer = request.Answer.Trim();
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return ServiceResult.Ok(MapToDto(existing));
    }

    public async Task<ServiceResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.Faqs.GetByIdAsync(id, cancellationToken);
        if (existing == null)
        {
            return ServiceResult.NotFound("FAQ entry not found.");
        }

        _unitOfWork.Faqs.Remove(existing);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return ServiceResult.Ok();
    }

    private static FaqItemModel MapToDto(QuestionAnswer entity) => new()
    {
        Id = entity.Id,
        Question = entity.Question,
        Answer = entity.Answer,
        CreatedAt = entity.CreatedAt,
        ModifiedAt = entity.ModifiedAt
    };
}