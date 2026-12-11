using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;
using RideShare.Infrastructure.Persistence;

namespace RideShare.Infrastructure.Repositories;

public sealed class IdempotencyStore : IIdempotencyStore
{
    private const int MaxAcquireAttempts = 3;
    private static readonly TimeSpan CompletedTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan InProgressTimeout = TimeSpan.FromMinutes(2);
    private static readonly SemaphoreSlim[] NonRelationalStripes =
        Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;

    public IdempotencyStore(IServiceScopeFactory scopeFactory, TimeProvider? timeProvider = null)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<IdempotencyAcquireResult> TryAcquireAsync(
        Guid userId,
        string requestMethod,
        string requestPath,
        string idempotencyKey,
        string requestHash,
        CancellationToken cancellationToken = default)
    {
        var normalizedMethod = requestMethod.Trim().ToUpperInvariant();
        var normalizedPath = TruncatePath(requestPath.Trim().ToLowerInvariant());

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var isRelational = db.Database.IsRelational();

        SemaphoreSlim? stripe = null;
        if (!isRelational)
        {
            var stripeIndex = (HashCode.Combine(userId, normalizedMethod, normalizedPath, idempotencyKey) & int.MaxValue)
                              % NonRelationalStripes.Length;
            stripe = NonRelationalStripes[stripeIndex];
            await stripe.WaitAsync(cancellationToken);
        }

        try
        {
            for (var attempt = 0; attempt < MaxAcquireAttempts; attempt++)
            {
                var now = _timeProvider.GetUtcNow().UtcDateTime;
                var existing = await db.IdempotencyRecords
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        r => r.UserId == userId
                             && r.RequestMethod == normalizedMethod
                             && r.RequestPath == normalizedPath
                             && r.IdempotencyKey == idempotencyKey,
                        cancellationToken);

                if (existing != null)
                {
                    if (!IsExpired(existing, now))
                    {
                        return EvaluateExisting(existing, requestHash);
                    }

                    await DeleteExpiredByKeyAsync(
                        db,
                        isRelational,
                        userId,
                        normalizedMethod,
                        normalizedPath,
                        idempotencyKey,
                        now,
                        cancellationToken);
                }

                var record = new IdempotencyRecord
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    RequestMethod = normalizedMethod,
                    RequestPath = normalizedPath,
                    IdempotencyKey = idempotencyKey,
                    RequestHash = requestHash,
                    IsCompleted = false,
                    CreatedAtUtc = now,
                    ExpiresAtUtc = now.Add(CompletedTtl)
                };

                db.IdempotencyRecords.Add(record);
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                    return new IdempotencyAcquireResult(IdempotencyAcquireStatus.Acquired, record.Id);
                }
                catch (DbUpdateConcurrencyException)
                {
                    db.ChangeTracker.Clear();
                }
                catch (DbUpdateException ex) when (IsUniqueViolation(ex))
                {
                    db.ChangeTracker.Clear();
                }

                var concurrent = await db.IdempotencyRecords
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        r => r.UserId == userId
                             && r.RequestMethod == normalizedMethod
                             && r.RequestPath == normalizedPath
                             && r.IdempotencyKey == idempotencyKey,
                        cancellationToken);

                if (concurrent == null)
                {
                    continue;
                }

                var recheckNow = _timeProvider.GetUtcNow().UtcDateTime;
                if (IsExpired(concurrent, recheckNow))
                {
                    continue;
                }

                return EvaluateExisting(concurrent, requestHash);
            }

            return new IdempotencyAcquireResult(IdempotencyAcquireStatus.InProgress);
        }
        finally
        {
            stripe?.Release();
        }
    }

    public async Task CompleteAsync(
        Guid recordId,
        int statusCode,
        string contentType,
        string? responseBody,
        string? locationHeader,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var expiresAtUtc = now.Add(CompletedTtl);
        var normalizedContentType = string.IsNullOrWhiteSpace(contentType)
            ? "application/json; charset=utf-8"
            : Truncate(contentType.Trim(), 128);
        var normalizedLocation = string.IsNullOrWhiteSpace(locationHeader)
            ? null
            : Truncate(locationHeader.Trim(), 512);

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (db.Database.IsRelational())
        {
            await db.IdempotencyRecords
                .Where(r => r.Id == recordId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(r => r.IsCompleted, true)
                        .SetProperty(r => r.ResponseStatusCode, statusCode)
                        .SetProperty(r => r.ResponseContentType, normalizedContentType)
                        .SetProperty(r => r.ResponseBody, responseBody)
                        .SetProperty(r => r.LocationHeader, normalizedLocation)
                        .SetProperty(r => r.ExpiresAtUtc, expiresAtUtc),
                    cancellationToken);
            return;
        }

        var record = await db.IdempotencyRecords
            .FirstOrDefaultAsync(r => r.Id == recordId, cancellationToken);
        if (record == null)
        {
            return;
        }

        record.IsCompleted = true;
        record.ResponseStatusCode = statusCode;
        record.ResponseContentType = normalizedContentType;
        record.ResponseBody = responseBody;
        record.LocationHeader = normalizedLocation;
        record.ExpiresAtUtc = expiresAtUtc;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ReleaseAsync(Guid recordId, CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (db.Database.IsRelational())
        {
            await db.IdempotencyRecords
                .Where(r => r.Id == recordId && !r.IsCompleted)
                .ExecuteDeleteAsync(cancellationToken);
            return;
        }

        var record = await db.IdempotencyRecords
            .FirstOrDefaultAsync(r => r.Id == recordId && !r.IsCompleted, cancellationToken);
        if (record != null)
        {
            db.IdempotencyRecords.Remove(record);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<int> PurgeExpiredAsync(
        int batchSize = 500,
        CancellationToken cancellationToken = default)
    {
        var effectiveBatchSize = Math.Clamp(batchSize, 1, 5000);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (db.Database.IsRelational())
        {
            var expiredIds = db.IdempotencyRecords
                .Where(r => r.ExpiresAtUtc <= utcNow)
                .OrderBy(r => r.ExpiresAtUtc)
                .Select(r => r.Id)
                .Take(effectiveBatchSize);

            return await db.IdempotencyRecords
                .Where(r => expiredIds.Contains(r.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }

        var expired = await db.IdempotencyRecords
            .Where(r => r.ExpiresAtUtc <= utcNow)
            .OrderBy(r => r.ExpiresAtUtc)
            .Take(effectiveBatchSize)
            .ToListAsync(cancellationToken);

        if (expired.Count == 0)
        {
            return 0;
        }

        db.IdempotencyRecords.RemoveRange(expired);
        try
        {
            return await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return 0;
        }
    }

    private static async Task DeleteExpiredByKeyAsync(
        AppDbContext db,
        bool isRelational,
        Guid userId,
        string normalizedMethod,
        string normalizedPath,
        string idempotencyKey,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var inProgressCutoff = utcNow.Subtract(InProgressTimeout);

        if (isRelational)
        {
            await db.IdempotencyRecords
                .Where(r => r.UserId == userId
                            && r.RequestMethod == normalizedMethod
                            && r.RequestPath == normalizedPath
                            && r.IdempotencyKey == idempotencyKey
                            && ((r.IsCompleted && r.ExpiresAtUtc <= utcNow)
                                || (!r.IsCompleted && r.CreatedAtUtc <= inProgressCutoff)))
                .ExecuteDeleteAsync(cancellationToken);
            return;
        }

        var expired = await db.IdempotencyRecords
            .FirstOrDefaultAsync(
                r => r.UserId == userId
                     && r.RequestMethod == normalizedMethod
                     && r.RequestPath == normalizedPath
                     && r.IdempotencyKey == idempotencyKey
                     && ((r.IsCompleted && r.ExpiresAtUtc <= utcNow)
                         || (!r.IsCompleted && r.CreatedAtUtc <= inProgressCutoff)),
                cancellationToken);
        if (expired != null)
        {
            db.IdempotencyRecords.Remove(expired);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static bool IsExpired(IdempotencyRecord record, DateTime utcNow) =>
        record.IsCompleted
            ? record.ExpiresAtUtc <= utcNow
            : record.CreatedAtUtc <= utcNow.Subtract(InProgressTimeout);

    private static IdempotencyAcquireResult EvaluateExisting(IdempotencyRecord existing, string requestHash)
    {
        if (!existing.IsCompleted)
        {
            return new IdempotencyAcquireResult(IdempotencyAcquireStatus.InProgress);
        }

        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
        {
            return new IdempotencyAcquireResult(IdempotencyAcquireStatus.PayloadMismatch);
        }

        return new IdempotencyAcquireResult(
            IdempotencyAcquireStatus.Replay,
            existing.Id,
            new IdempotencyReplayData(
                existing.ResponseStatusCode ?? 200,
                existing.ResponseContentType ?? "application/json; charset=utf-8",
                existing.ResponseBody,
                existing.LocationHeader));
    }

    private static string TruncatePath(string path) =>
        path.Length <= 256 ? path : path[..256];

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}