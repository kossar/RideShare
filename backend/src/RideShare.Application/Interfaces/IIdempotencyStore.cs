namespace RideShare.Application.Interfaces;

public enum IdempotencyAcquireStatus
{
    Acquired,
    Replay,
    PayloadMismatch,
    InProgress
}

public sealed record IdempotencyReplayData(
    int StatusCode,
    string ContentType,
    string? ResponseBody,
    string? LocationHeader);

public sealed record IdempotencyAcquireResult(
    IdempotencyAcquireStatus Status,
    Guid? RecordId = null,
    IdempotencyReplayData? Replay = null);

public interface IIdempotencyStore
{
    Task<IdempotencyAcquireResult> TryAcquireAsync(
        Guid userId,
        string requestMethod,
        string requestPath,
        string idempotencyKey,
        string requestHash,
        CancellationToken cancellationToken = default);

    Task CompleteAsync(
        Guid recordId,
        int statusCode,
        string contentType,
        string? responseBody,
        string? locationHeader,
        CancellationToken cancellationToken = default);

    Task ReleaseAsync(
        Guid recordId,
        CancellationToken cancellationToken = default);

    Task<int> PurgeExpiredAsync(
        int batchSize = 500,
        CancellationToken cancellationToken = default);
}

public interface IIdempotencyMutationState
{
    bool HasCommitted { get; }
    void BeginTransaction();
    void RecordWrite();
    void CommitTransaction();
    void EndTransaction();
}