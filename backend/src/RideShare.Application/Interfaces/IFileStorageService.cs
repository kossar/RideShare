namespace RideShare.Application.Interfaces;

/// <summary>
/// Represents a stored file's internal storage key, client-accessible public URL,
/// and optional host-independent reference to persist in the database.
/// </summary>
public sealed record StoredFileResult(
    string StorageKey,
    string PublicUrl,
    string? PersistedUrl = null)
{
    /// <summary>
    /// Host-independent URL or path to persist in the database.
    /// Falls back to <see cref="PublicUrl"/> when a provider already emits canonical host-independent URLs.
    /// </summary>
    public string PersistedValue => string.IsNullOrWhiteSpace(PersistedUrl) ? PublicUrl : PersistedUrl;
}

/// <summary>
/// Abstraction for storing and deleting uploaded media files across storage providers (local disk, S3/R2, Azure Blob).
/// Implementations must always generate safe random filenames and never trust caller-supplied paths.
/// </summary>
public interface IFileStorageService
{
    Task<StoredFileResult> SaveAsync(
        Stream content,
        string contentType,
        string fileExtension,
        string? category = null,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        string? fileUrlOrKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves a stored file URL or relative path (including legacy relative <c>/api/uploads/...</c> values)
    /// into a client-resolvable absolute HTTP(S) URL.
    /// </summary>
    string? ResolvePublicUrl(string? fileUrlOrKey) => fileUrlOrKey;
}