using RideShare.Application.DTOs.Common;

namespace RideShare.Application.Interfaces;

public static class AvatarUploadConstraints
{
    public const long MaxFileSizeBytes = 2 * 1024 * 1024;
    public const int MaxDimensionPixels = 512;
}

public sealed record ProcessedAvatarImage(
    byte[] Content,
    string ContentType,
    string FileExtension);

/// <summary>
/// Validates uploaded avatar image bytes via magic signatures, strips metadata, and normalizes dimensions.
/// </summary>
public interface IAvatarImageProcessor
{
    Task<ServiceResult<ProcessedAvatarImage>> ValidateAndNormalizeAsync(
        Stream? content,
        long length,
        string? declaredContentType,
        CancellationToken cancellationToken = default);
}