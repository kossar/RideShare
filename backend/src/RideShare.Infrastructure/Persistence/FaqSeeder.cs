using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RideShare.Domain.Entities;
using RideShare.Domain.Identity;

namespace RideShare.Infrastructure.Persistence;

public static class FaqSeeder
{
    private static readonly SemaphoreSlim SeedLock = new(1, 1);
    private static readonly Guid SystemUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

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

    public static async Task EnsureSeededAsync(AppDbContext dbContext, CancellationToken cancellationToken = default)
    {
        if (await dbContext.QuestionAnswer.AsNoTracking().AnyAsync(cancellationToken))
        {
            return;
        }

        await SeedLock.WaitAsync(cancellationToken);
        try
        {
            if (await dbContext.QuestionAnswer.AsNoTracking().AnyAsync(cancellationToken))
            {
                return;
            }

            if (!await dbContext.Users.AsNoTracking().AnyAsync(u => u.Id == SystemUserId, cancellationToken))
            {
                dbContext.Users.Add(new User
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
                dbContext.QuestionAnswer.Add(new QuestionAnswer
                {
                    Id = id,
                    UserId = SystemUserId,
                    Question = question,
                    Answer = answer
                });
            }

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            SeedLock.Release();
        }
    }
}

public sealed class FaqSeedingHostedService : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<FaqSeedingHostedService> _logger;

    public FaqSeedingHostedService(
        IServiceScopeFactory scopeFactory,
        ILogger<FaqSeedingHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await FaqSeeder.EnsureSeededAsync(dbContext, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Skipping default FAQ seeding on startup.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}