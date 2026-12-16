namespace RideShare.Domain.Entities;

public class IdempotencyRecord
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string RequestMethod { get; private set; } = default!;
    public string RequestPath { get; private set; } = default!;
    public string IdempotencyKey { get; private set; } = default!;
    public string RequestHash { get; private set; } = default!;
    public bool IsCompleted { get; private set; }
    public int? ResponseStatusCode { get; private set; }
    public string? ResponseContentType { get; private set; }
    public string? ResponseBody { get; private set; }
    public string? LocationHeader { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }

    private IdempotencyRecord()
    {
    }

    public IdempotencyRecord(
        Guid id,
        Guid userId,
        string requestMethod,
        string requestPath,
        string idempotencyKey,
        string requestHash,
        DateTime createdAtUtc,
        DateTime expiresAtUtc)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Id cannot be empty.", nameof(id));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(requestMethod);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(requestHash);

        Id = id;
        UserId = userId;
        RequestMethod = requestMethod.Trim();
        RequestPath = requestPath.Trim();
        IdempotencyKey = idempotencyKey;
        RequestHash = requestHash;
        IsCompleted = false;
        CreatedAtUtc = DateTime.SpecifyKind(createdAtUtc, DateTimeKind.Utc);
        ExpiresAtUtc = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc);
    }

    public static IdempotencyRecord CreateInProgress(
        Guid id,
        Guid userId,
        string requestMethod,
        string requestPath,
        string idempotencyKey,
        string requestHash,
        DateTime createdAtUtc,
        DateTime expiresAtUtc) =>
        new(id, userId, requestMethod, requestPath, idempotencyKey, requestHash, createdAtUtc, expiresAtUtc);

    public void MarkCompleted(
        int statusCode,
        string responseContentType,
        string? responseBody,
        string? locationHeader,
        DateTime expiresAtUtc)
    {
        if (statusCode is < 100 or > 599)
        {
            throw new ArgumentOutOfRangeException(nameof(statusCode), statusCode, "ResponseStatusCode must be a valid HTTP status code (100-599).");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(responseContentType);

        IsCompleted = true;
        ResponseStatusCode = statusCode;
        ResponseContentType = responseContentType.Trim();
        ResponseBody = responseBody;
        LocationHeader = string.IsNullOrWhiteSpace(locationHeader) ? null : locationHeader.Trim();
        ExpiresAtUtc = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc);
    }
}