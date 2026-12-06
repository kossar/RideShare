using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Faq;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class FaqRepository : BaseRepository<QuestionAnswer>, IFaqRepository
{
    private const int MaxSearchLength = 200;

    public FaqRepository(AppDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<IReadOnlyList<FaqItemModel>> GetAllAsync(string? search, CancellationToken cancellationToken = default)
    {
        var query = ReadOnlyQueryable;

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.Length > MaxSearchLength)
            {
                term = term[..MaxSearchLength];
            }

            if (DbContext.Database.IsNpgsql())
            {
                var pattern = $"%{EscapeLike(term)}%";
                query = query.Where(q =>
                    EF.Functions.ILike(q.Question, pattern)
                    || EF.Functions.ILike(q.Answer, pattern));
            }
            else
            {
                query = query.Where(q =>
                    q.Question.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || q.Answer.Contains(term, StringComparison.OrdinalIgnoreCase));
            }
        }

        return await query
            .OrderBy(q => q.CreatedAt)
            .Take(100)
            .Select(q => new FaqItemModel
            {
                Id = q.Id,
                Question = q.Question,
                Answer = q.Answer,
                CreatedAt = q.CreatedAt,
                ModifiedAt = q.ModifiedAt
            })
            .ToListAsync(cancellationToken);
    }

    public Task<QuestionAnswer?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Queryable
            .FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);
}