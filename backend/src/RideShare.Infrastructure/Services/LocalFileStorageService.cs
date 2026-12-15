using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RideShare.Application.Interfaces;

namespace RideShare.Infrastructure.Services;

public sealed partial class LocalFileStorageService : IFileStorageService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".webp"
    };

    private readonly string _rootPath;
    private readonly string _rootPrefixWithSeparator;
    private readonly string _publicBaseUrl;
    private readonly string _requestPathPrefix;
    private readonly ILogger<LocalFileStorageService> _logger;

    public LocalFileStorageService(
        IOptions<FileStorageOptions> options,
        IHostEnvironment environment,
        ILogger<LocalFileStorageService>? logger = null)
    {
        var opts = options.Value;
        _rootPath = opts.ResolveLocalRootPath(environment.ContentRootPath);
        _rootPrefixWithSeparator = _rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootPath
            : _rootPath + Path.DirectorySeparatorChar;
        _publicBaseUrl = string.IsNullOrWhiteSpace(opts.PublicBaseUrl)
            ? "/api/uploads"
            : opts.PublicBaseUrl.Trim().TrimEnd('/');
        _requestPathPrefix = opts.ResolveRequestPath();
        _logger = logger ?? NullLogger<LocalFileStorageService>.Instance;
    }

    public async Task<StoredFileResult> SaveAsync(
        Stream content,
        string contentType,
        string fileExtension,
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var normalizedExt = NormalizeExtension(fileExtension);
        var safeCategory = NormalizeCategory(category);
        var fileName = $"{Guid.NewGuid():N}{normalizedExt}";
        var storageKey = $"{safeCategory}/{fileName}";

        var categoryDir = Path.GetFullPath(Path.Combine(_rootPath, safeCategory));
        EnsureWithinRoot(categoryDir);
        Directory.CreateDirectory(categoryDir);

        var targetPath = Path.GetFullPath(Path.Combine(categoryDir, fileName));
        EnsureWithinRoot(targetPath);

        if (content.CanSeek)
        {
            content.Position = 0;
        }

        await using var fileStream = new FileStream(
            targetPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);
        await content.CopyToAsync(fileStream, cancellationToken);

        var publicUrl = $"{_publicBaseUrl}/{storageKey}";
        return new StoredFileResult(storageKey, publicUrl);
    }

    public Task DeleteAsync(
        string? fileUrlOrKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var relativeKey = ExtractRelativeKey(fileUrlOrKey);
        if (relativeKey == null)
        {
            return Task.CompletedTask;
        }

        var segments = relativeKey.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".." || s.Contains('\\') || s.Contains(':')))
        {
            _logger.LogWarning("Rejected unsafe file storage delete key: {Key}", fileUrlOrKey);
            return Task.CompletedTask;
        }

        var candidatePath = Path.GetFullPath(Path.Combine([_rootPath, .. segments]));
        if (!candidatePath.StartsWith(_rootPrefixWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Rejected file deletion outside storage root: {Key}", fileUrlOrKey);
            return Task.CompletedTask;
        }

        if (File.Exists(candidatePath))
        {
            File.Delete(candidatePath);
        }

        return Task.CompletedTask;
    }

    private string? ExtractRelativeKey(string? fileUrlOrKey)
    {
        if (string.IsNullOrWhiteSpace(fileUrlOrKey))
        {
            return null;
        }

        var trimmed = fileUrlOrKey.Trim();
        if (trimmed.StartsWith($"{_publicBaseUrl}/", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[(_publicBaseUrl.Length + 1)..];
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            trimmed = uri.AbsolutePath;
        }

        if (trimmed.StartsWith($"{_requestPathPrefix}/", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed[(_requestPathPrefix.Length + 1)..];
        }

        return trimmed.TrimStart('/');
    }

    private void EnsureWithinRoot(string fullPath)
    {
        if (!fullPath.StartsWith(_rootPrefixWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Resolved storage path escapes configured root directory.");
        }
    }

    private static string NormalizeExtension(string fileExtension)
    {
        var ext = fileExtension?.Trim() ?? string.Empty;
        if (!ext.StartsWith('.'))
        {
            ext = "." + ext;
        }

        if (!AllowedExtensions.Contains(ext))
        {
            throw new ArgumentException($"Unsupported file extension '{fileExtension}'.", nameof(fileExtension));
        }

        return ext.ToLowerInvariant();
    }

    private static string NormalizeCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return "avatars";
        }

        var trimmed = category.Trim().ToLowerInvariant();
        if (!SafeCategoryRegex().IsMatch(trimmed))
        {
            throw new ArgumentException($"Invalid storage category '{category}'.", nameof(category));
        }

        return trimmed;
    }

    [GeneratedRegex("^[a-z0-9_-]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeCategoryRegex();
}