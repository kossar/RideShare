using RideShare.Application.DTOs.Common;
using RideShare.Application.Interfaces;
using SkiaSharp;

namespace RideShare.Infrastructure.Services;

public sealed class SkiaAvatarImageProcessor : IAvatarImageProcessor
{
    private const int MaxSourceDimensionPixels = 8192;
    private const long MaxSourcePixelCount = 25_000_000;

    private static readonly HashSet<string> AllowedDeclaredMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/jpg",
        "image/png",
        "image/webp",
        "application/octet-stream"
    };

    private enum DetectedImageKind
    {
        Jpeg,
        Png,
        Webp
    }

    public async Task<ServiceResult<ProcessedAvatarImage>> ValidateAndNormalizeAsync(
        Stream? content,
        long length,
        string? declaredContentType,
        CancellationToken cancellationToken = default)
    {
        if (content == null || length <= 0)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>("Avatar image file is required.");
        }

        if (length > AvatarUploadConstraints.MaxFileSizeBytes)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                $"Avatar image must not exceed {AvatarUploadConstraints.MaxFileSizeBytes / (1024 * 1024)} MB.");
        }

        if (!IsDeclaredContentTypeAllowed(declaredContentType))
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                "Unsupported image content type. Only JPEG, PNG, and WebP images are allowed.");
        }

        var bytes = await ReadBoundedBytesAsync(content, AvatarUploadConstraints.MaxFileSizeBytes, cancellationToken);
        if (bytes == null)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                $"Avatar image must not exceed {AvatarUploadConstraints.MaxFileSizeBytes / (1024 * 1024)} MB.");
        }

        if (bytes.Length == 0)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>("Avatar image file is required.");
        }

        var magicKind = DetectFormatFromMagicBytes(bytes);
        if (magicKind == null)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                "Invalid image file. Only JPEG, PNG, and WebP images are allowed.");
        }

        using var skData = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(skData);
        if (codec == null)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                "Invalid or corrupted image file. Only JPEG, PNG, and WebP images are allowed.");
        }

        if (!MatchesDecodedFormat(magicKind.Value, codec.EncodedFormat))
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                "Invalid image file. Only JPEG, PNG, and WebP images are allowed.");
        }

        var info = codec.Info;
        if (info.Width <= 0
            || info.Height <= 0
            || info.Width > MaxSourceDimensionPixels
            || info.Height > MaxSourceDimensionPixels
            || (long)info.Width * info.Height > MaxSourcePixelCount)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                "Image dimensions are outside the allowed limits.");
        }

        using var decoded = SKBitmap.Decode(codec);
        if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                "Invalid or corrupted image file. Only JPEG, PNG, and WebP images are allowed.");
        }

        using var normalized = OrientAndResize(decoded, codec.EncodedOrigin, AvatarUploadConstraints.MaxDimensionPixels);
        using var image = SKImage.FromBitmap(normalized);

        var (skFormat, quality, outputContentType, outputExtension) = GetOutputSpec(magicKind.Value);
        using var encoded = image.Encode(skFormat, quality);
        if (encoded == null)
        {
            return ServiceResult.BadRequest<ProcessedAvatarImage>(
                "Failed to process the uploaded image.");
        }

        return ServiceResult.Ok(new ProcessedAvatarImage(encoded.ToArray(), outputContentType, outputExtension));
    }

    private static SKBitmap OrientAndResize(SKBitmap source, SKEncodedOrigin origin, int maxDimension)
    {
        var swapsDimensions = origin is SKEncodedOrigin.LeftTop
            or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom
            or SKEncodedOrigin.LeftBottom;

        var orientedWidth = swapsDimensions ? source.Height : source.Width;
        var orientedHeight = swapsDimensions ? source.Width : source.Height;

        var scale = Math.Min(
            1.0,
            Math.Min((double)maxDimension / orientedWidth, (double)maxDimension / orientedHeight));
        var targetWidth = Math.Max(1, (int)Math.Round(orientedWidth * scale));
        var targetHeight = Math.Max(1, (int)Math.Round(orientedHeight * scale));

        var targetInfo = new SKImageInfo(targetWidth, targetHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        var result = new SKBitmap(targetInfo);
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);

        var scaleX = (float)targetWidth / orientedWidth;
        var scaleY = (float)targetHeight / orientedHeight;
        canvas.Scale(scaleX, scaleY);
        ApplyOriginTransform(canvas, origin, source.Width, source.Height);

        using var paint = new SKPaint { IsAntialias = true };
        using var sourceImage = SKImage.FromBitmap(source);
        canvas.DrawImage(sourceImage, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        canvas.Flush();

        return result;
    }

    private static void ApplyOriginTransform(SKCanvas canvas, SKEncodedOrigin origin, int width, int height)
    {
        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Scale(-1, 1);
                canvas.Translate(-width, 0);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(width, height);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Scale(1, -1);
                canvas.Translate(0, -height);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.Translate(height, 0);
                canvas.RotateDegrees(90);
                canvas.Scale(1, -1);
                canvas.Translate(0, -height);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(height, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(0, width);
                canvas.RotateDegrees(270);
                canvas.Scale(1, -1);
                canvas.Translate(0, -height);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, width);
                canvas.RotateDegrees(270);
                break;
        }
    }

    private static bool IsDeclaredContentTypeAllowed(string? declaredContentType)
    {
        if (string.IsNullOrWhiteSpace(declaredContentType))
        {
            return true;
        }

        var mediaType = declaredContentType.Split(';', 2)[0].Trim();
        return string.IsNullOrEmpty(mediaType) || AllowedDeclaredMimeTypes.Contains(mediaType);
    }

    private static async Task<byte[]?> ReadBoundedBytesAsync(
        Stream stream,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        if (stream.CanSeek)
        {
            stream.Position = 0;
        }

        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        long totalRead = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                return null;
            }

            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private static DetectedImageKind? DetectFormatFromMagicBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3
            && bytes[0] == 0xFF
            && bytes[1] == 0xD8
            && bytes[2] == 0xFF)
        {
            return DetectedImageKind.Jpeg;
        }

        if (bytes.Length >= 8
            && bytes[0] == 0x89
            && bytes[1] == 0x50
            && bytes[2] == 0x4E
            && bytes[3] == 0x47
            && bytes[4] == 0x0D
            && bytes[5] == 0x0A
            && bytes[6] == 0x1A
            && bytes[7] == 0x0A)
        {
            return DetectedImageKind.Png;
        }

        if (bytes.Length >= 12
            && bytes[0] == (byte)'R'
            && bytes[1] == (byte)'I'
            && bytes[2] == (byte)'F'
            && bytes[3] == (byte)'F'
            && bytes[8] == (byte)'W'
            && bytes[9] == (byte)'E'
            && bytes[10] == (byte)'B'
            && bytes[11] == (byte)'P')
        {
            return DetectedImageKind.Webp;
        }

        return null;
    }

    private static bool MatchesDecodedFormat(DetectedImageKind magicKind, SKEncodedImageFormat decodedFormat) =>
        magicKind switch
        {
            DetectedImageKind.Jpeg => decodedFormat == SKEncodedImageFormat.Jpeg,
            DetectedImageKind.Png => decodedFormat == SKEncodedImageFormat.Png,
            DetectedImageKind.Webp => decodedFormat == SKEncodedImageFormat.Webp,
            _ => false
        };

    private static (SKEncodedImageFormat Format, int Quality, string ContentType, string Extension) GetOutputSpec(
        DetectedImageKind kind) =>
        kind switch
        {
            DetectedImageKind.Jpeg => (SKEncodedImageFormat.Jpeg, 85, "image/jpeg", ".jpg"),
            DetectedImageKind.Png => (SKEncodedImageFormat.Png, 100, "image/png", ".png"),
            DetectedImageKind.Webp => (SKEncodedImageFormat.Webp, 85, "image/webp", ".webp"),
            _ => throw new InvalidOperationException($"Unsupported image kind: {kind}")
        };
}