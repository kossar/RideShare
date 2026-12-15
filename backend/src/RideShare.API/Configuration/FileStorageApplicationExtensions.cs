using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using RideShare.Infrastructure.Services;

namespace RideShare.API.Configuration;

/// <summary>
/// Configures static file serving for locally stored user uploads (e.g. profile avatars).
/// </summary>
public static class FileStorageApplicationExtensions
{
    /// <summary>
    /// Serves locally stored uploaded images when <c>FileStorage:Provider</c> is set to <c>Local</c>.
    /// </summary>
    public static IApplicationBuilder UseLocalFileStorage(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<FileStorageOptions>>().Value;
        if (!string.IsNullOrWhiteSpace(options.Provider)
            && !string.Equals(options.Provider.Trim(), FileStorageOptions.LocalProvider, StringComparison.OrdinalIgnoreCase))
        {
            return app;
        }

        var localRoot = options.ResolveLocalRootPath(app.Environment.ContentRootPath);
        Directory.CreateDirectory(localRoot);

        var requestPath = options.ResolveRequestPath();
        var contentTypeProvider = new FileExtensionContentTypeProvider();
        contentTypeProvider.Mappings.Clear();
        contentTypeProvider.Mappings[".jpg"] = "image/jpeg";
        contentTypeProvider.Mappings[".jpeg"] = "image/jpeg";
        contentTypeProvider.Mappings[".png"] = "image/png";
        contentTypeProvider.Mappings[".webp"] = "image/webp";

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(localRoot),
            RequestPath = requestPath,
            ContentTypeProvider = contentTypeProvider,
            ServeUnknownFileTypes = false,
            OnPrepareResponse = context =>
            {
                context.Context.Response.Headers.XContentTypeOptions = "nosniff";
                context.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            }
        });

        return app;
    }
}