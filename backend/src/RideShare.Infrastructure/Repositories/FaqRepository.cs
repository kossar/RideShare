using Microsoft.EntityFrameworkCore;
using RideShare.Application.DTOs.Faq;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public class FaqRepository : IFaqRepository
{
    private static readonly SemaphoreSlim SeedLock = new(1, 1);
    private static readonly Guid SystemUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private const int MaxSearchLength = 200;

    private static readonly (Guid Id, string Question, string Answer)[] DefaultFaqs =
    {
        (
            Guid.Parse("00000000-0000-0000-0000-000000000101"),
            "Kuidas lisada sõidusoov või sõidupakkumine?",
            "Logi sisse oma kontoga, vali menüüst 'Soovid' või 'Pakkumised' ning klõpsa nupul 'Tahan küüti' või 'Paku küüti'. Täida alguskoht, sihtkoht, aeg, hind ja kinnita kuulutus."
        ),
        (
            Guid.Parse("00000000-0000-0000-0000-000000000102"),
            "Miks ma ei näe kuulutuse kontaktandmeid enne sisselogimist?",
            "Kasutajate privaatsuse kaitsmiseks on täpsed aadressid, telefoninumbrid ja e-mailid nähtavad ainult sisseloginud kasutajatele kuulutuse detailvaates."
        ),
        (
            Guid.Parse("00000000-0000-0000-0000-000000000103"),
            "Kuidas toimub sõidu broneerimine ja kinnitamine?",
            "Ava sobiva kuulutuse detailvaade ning klõpsa 'Esita soov' (pakkumisel) või 'Tee pakkumine' (soovil). Kuulutuse omanik saab taotluse kinnitada või sellest keelduda."
        ),
        (
            Guid.Parse("00000000-0000-0000-0000-000000000104"),
            "Kas saan lisada korduvaid sõite mitmeks kuupäevaks korraga?",
            "Jah. Kuulutuse loomise sammus 'Üldandmed' saad jaotises 'Korduv sõit' lisada kuni 12 väljumisaega korraga, mis seotakse ühe korduva plaani alla."
        ),
        (
            Guid.Parse("00000000-0000-0000-0000-000000000105"),
            "Kust näen kõiki oma eelseisvaid sõite?",
            "Sisseloginud kasutajana vali ülemisest menüüst 'Minu plaan', kus näed nii reisija kui ka juhi rollis olevaid eelseisvaid sõite ja nende kinnitusstaatust."
        ),
        (
            Guid.Parse("00000000-0000-0000-0000-000000000106"),
            "Kuidas muuta oma profiili või kustutada konto?",
            "Klõpsa paremal ülanurgas oma profiiliikoonil ja vali 'Profiil'. Seal saad uuendada oma nime, telefoninumbrit ja e-maili või konto jäädavalt kustutada."
        )
    };

    private readonly AppDbContext _dbContext;

    public FaqRepository(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<FaqItemModel>> GetAllAsync(string? search, CancellationToken cancellationToken = default)
    {
        await EnsureSeededAsync(cancellationToken);

        var query = _dbContext.QuestionAnswer
            .AsNoTracking()
            .Where(q => !q.IsDeleted);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.Length > MaxSearchLength)
            {
                term = term[..MaxSearchLength];
            }

            if (_dbContext.Database.IsNpgsql())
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
        return _dbContext.QuestionAnswer
            .FirstOrDefaultAsync(q => !q.IsDeleted && q.Id == id, cancellationToken);
    }

    public QuestionAnswer Add(QuestionAnswer entity) => _dbContext.QuestionAnswer.Add(entity).Entity;

    public void Remove(QuestionAnswer entity) => _dbContext.QuestionAnswer.Remove(entity);

    private async Task EnsureSeededAsync(CancellationToken cancellationToken)
    {
        if (await _dbContext.QuestionAnswer.AsNoTracking().AnyAsync(cancellationToken))
        {
            return;
        }

        await SeedLock.WaitAsync(cancellationToken);
        try
        {
            if (await _dbContext.QuestionAnswer.AsNoTracking().AnyAsync(cancellationToken))
            {
                return;
            }

            if (!await _dbContext.Users.AsNoTracking().AnyAsync(u => u.Id == SystemUserId, cancellationToken))
            {
                _dbContext.Users.Add(new User
                {
                    Id = SystemUserId,
                    UserName = "system@rideshare.local",
                    NormalizedUserName = "SYSTEM@RIDESHARE.LOCAL",
                    Email = "system@rideshare.local",
                    NormalizedEmail = "SYSTEM@RIDESHARE.LOCAL",
                    FirstName = "RideShare",
                    LastName = "System",
                    SecurityStamp = Guid.NewGuid().ToString("N"),
                    LockoutEnabled = true,
                    LockoutEnd = DateTimeOffset.MaxValue,
                    CreatedAt = DateTime.UtcNow
                });
            }

            foreach (var (id, question, answer) in DefaultFaqs)
            {
                _dbContext.QuestionAnswer.Add(new QuestionAnswer
                {
                    Id = id,
                    UserId = SystemUserId,
                    Question = question,
                    Answer = answer
                });
            }

            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            SeedLock.Release();
        }
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);
}