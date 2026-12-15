namespace RideShare.Infrastructure.Services;

public class FileStorageOptions
{
    public const string SectionName = "FileStorage";
    public const string LocalProvider = "Local";

    public string Provider { get; set; } = LocalProvider;
    public string LocalPath { get; set; } = "uploads";
    public string PublicBaseUrl { get; set; } = "/api/uploads";

    public string ResolveLocalRootPath(string contentRootPath)
    {
        var configured = string.IsNullOrWhiteSpace(LocalPath) ? "uploads" : LocalPath.Trim();
        return Path.IsPathRooted(configured)
            ? Path.GetFullPath(configured)
            : Path.GetFullPath(Path.Combine(contentRootPath, configured));
    }

    public string ResolveRequestPath()
    {
        var configured = string.IsNullOrWhiteSpace(PublicBaseUrl) ? "/api/uploads" : PublicBaseUrl.Trim();
        if (Uri.TryCreate(configured, UriKind.Absolute, out var uri))
        {
            var path = uri.AbsolutePath.TrimEnd('/');
            return string.IsNullOrEmpty(path) ? "/api/uploads" : path;
        }

        var normalized = configured.StartsWith('/') ? configured : $"/{configured}";
        normalized = normalized.TrimEnd('/');
        return string.IsNullOrEmpty(normalized) ? "/api/uploads" : normalized;
    }
}