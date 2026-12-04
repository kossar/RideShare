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

    public async Task<FaqItemModel> CreateAsync(CreateUpdateFaqRequest request, Guid adminUserId, CancellationToken cancellationToken = default)
    {
        var entity = new QuestionAnswer
        {
            UserId = adminUserId,
            Question = request.Question.Trim(),
            Answer = request.Answer.Trim()
        };

        var added = _unitOfWork.Faqs.Add(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapToDto(added);
    }

    public async Task<FaqItemModel?> UpdateAsync(Guid id, CreateUpdateFaqRequest request, CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.Faqs.GetByIdAsync(id, cancellationToken);
        if (existing == null)
        {
            return null;
        }

        existing.Question = request.Question.Trim();
        existing.Answer = request.Answer.Trim();
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapToDto(existing);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var existing = await _unitOfWork.Faqs.GetByIdAsync(id, cancellationToken);
        if (existing == null)
        {
            return false;
        }

        _unitOfWork.Faqs.Remove(existing);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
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