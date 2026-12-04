using RideShare.Application.DTOs.Faq;
using RideShare.Domain.Entities;

namespace RideShare.Application.Interfaces;

public interface IFaqRepository
{
    Task<IReadOnlyList<FaqItemModel>> GetAllAsync(string? search, CancellationToken cancellationToken = default);
    Task<QuestionAnswer?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    QuestionAnswer Add(QuestionAnswer entity);
    void Remove(QuestionAnswer entity);
}