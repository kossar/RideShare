using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Interfaces;
using RideShare.Application.Services;
using RideShare.Infrastructure.Services;
using SkiaSharp;
using Xunit;

namespace RideShare.UnitTests;

public class AvatarStorageAndProcessorTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        $"rideshare-unit-uploads-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task LocalFileStorageService_SavesWithRandomFilename_AndDeletesSafely()
    {
        var service = CreateStorageService();
        var payload = new byte[] { 1, 2, 3, 4 };
        await using var stream = new MemoryStream(payload);

        var stored = await service.SaveAsync(stream, "image/png", ".png", category: "avatars");

        stored.StorageKey.Should().StartWith("avatars/");
        stored.StorageKey.Should().EndWith(".png");
        stored.PublicUrl.Should().Be($"{FrontendOptions.DefaultBaseUrl}/api/uploads/{stored.StorageKey}");
        Uri.TryCreate(stored.PublicUrl, UriKind.Absolute, out var parsedUri).Should().BeTrue();
        parsedUri!.Scheme.Should().Be(Uri.UriSchemeHttps);

        var physicalPath = Path.Combine(_tempRoot, stored.StorageKey.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(physicalPath).Should().BeTrue();
        (await File.ReadAllBytesAsync(physicalPath)).Should().Equal(payload);

        // Traversal attempts must never escape storage root or throw
        await service.DeleteAsync("../../outside.txt");
        await service.DeleteAsync("..\\outside.txt");

        await service.DeleteAsync(stored.PublicUrl);
        File.Exists(physicalPath).Should().BeFalse();
    }

    [Fact]
    public async Task LocalFileStorageService_ResolvesRequestOriginAndPathBase_WhenPublicBaseUrlIsRelative()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("api.rideshare.ee");
        httpContext.Request.PathBase = new PathString("/rideshare");
        var httpContextAccessor = new HttpContextAccessor { HttpContext = httpContext };

        var service = CreateStorageService(httpContextAccessor: httpContextAccessor);
        await using var stream = new MemoryStream([1, 2, 3, 4]);

        var stored = await service.SaveAsync(stream, "image/jpeg", ".jpg", category: "avatars");

        stored.PublicUrl.Should().Be($"https://api.rideshare.ee/rideshare/api/uploads/{stored.StorageKey}");
        stored.PersistedValue.Should().Be($"/api/uploads/{stored.StorageKey}");

        var physicalPath = Path.Combine(_tempRoot, stored.StorageKey.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(physicalPath).Should().BeTrue();

        await service.DeleteAsync(stored.PublicUrl);
        File.Exists(physicalPath).Should().BeFalse();
    }

    [Fact]
    public async Task LocalFileStorageService_UsesConfiguredAbsolutePublicBaseUrl_AndDeletesViaRelativeKey()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("localhost:5000");
        var httpContextAccessor = new HttpContextAccessor { HttpContext = httpContext };

        var service = CreateStorageService(
            publicBaseUrl: "https://cdn.rideshare.ee/uploads/",
            httpContextAccessor: httpContextAccessor);
        await using var stream = new MemoryStream([5, 6, 7, 8]);

        var stored = await service.SaveAsync(stream, "image/webp", ".webp", category: "avatars");

        stored.PublicUrl.Should().Be($"https://cdn.rideshare.ee/uploads/{stored.StorageKey}");
        stored.PersistedValue.Should().Be($"/uploads/{stored.StorageKey}");
        service.ResolvePublicUrl($"/uploads/{stored.StorageKey}").Should().Be(stored.PublicUrl);

        var physicalPath = Path.Combine(_tempRoot, stored.StorageKey.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(physicalPath).Should().BeTrue();

        // Also supports deleting by legacy relative path or bare key
        await service.DeleteAsync($"/uploads/{stored.StorageKey}");
        File.Exists(physicalPath).Should().BeFalse();
    }

    [Fact]
    public void LocalFileStorageService_ResolvePublicUrl_NormalizesLegacyRelativeUrls_AndPreservesAbsoluteUrls()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "https";
        httpContext.Request.Host = new HostString("api.rideshare.ee");
        var service = CreateStorageService(httpContextAccessor: new HttpContextAccessor { HttpContext = httpContext });

        service.ResolvePublicUrl(null).Should().BeNull();
        service.ResolvePublicUrl("   ").Should().BeNull();
        service.ResolvePublicUrl("/api/uploads/avatars/legacy.jpg")
            .Should().Be("https://api.rideshare.ee/api/uploads/avatars/legacy.jpg");
        service.ResolvePublicUrl("https://cdn.example.com/avatars/existing.png")
            .Should().Be("https://cdn.example.com/avatars/existing.png");

        var fallbackService = CreateStorageService(frontendUrlProvider: new StubFrontendUrlProvider());
        fallbackService.ResolvePublicUrl("/api/uploads/avatars/legacy.jpg")
            .Should().Be("https://rideshare.test/api/uploads/avatars/legacy.jpg");
    }

    [Fact]
    public async Task LocalFileStorageService_RejectsUnsafeCategoryOrExtension()
    {
        var service = CreateStorageService();
        await using var stream = new MemoryStream([1, 2, 3]);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveAsync(stream, "image/svg+xml", ".svg", "avatars"));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.SaveAsync(stream, "image/png", ".png", "../escape"));
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg, "image/jpeg", ".jpg")]
    [InlineData(SKEncodedImageFormat.Png, "image/png", ".png")]
    [InlineData(SKEncodedImageFormat.Webp, "image/webp", ".webp")]
    public async Task SkiaAvatarImageProcessor_AcceptsValidImages_AndResizesOversizedDimensions(
        SKEncodedImageFormat format,
        string contentType,
        string expectedExtension)
    {
        var processor = new SkiaAvatarImageProcessor();
        var rawBytes = CreateEncodedImage(1024, 512, format);
        await using var stream = new MemoryStream(rawBytes);

        var result = await processor.ValidateAndNormalizeAsync(stream, rawBytes.Length, contentType);

        result.IsSuccess.Should().BeTrue();
        result.Data!.ContentType.Should().Be(contentType);
        result.Data.FileExtension.Should().Be(expectedExtension);

        using var decoded = SKBitmap.Decode(result.Data.Content);
        decoded.Should().NotBeNull();
        decoded!.Width.Should().Be(512);
        decoded.Height.Should().Be(256);
    }

    [Fact]
    public async Task SkiaAvatarImageProcessor_StripsExifMetadataFromJpeg()
    {
        var processor = new SkiaAvatarImageProcessor();
        var baseJpeg = CreateEncodedImage(200, 200, SKEncodedImageFormat.Jpeg);
        var jpegWithExif = InjectJpegExifApp1Segment(baseJpeg, "Exif\0\0GPS_SECRET_COORDINATES_CAMERA_MODEL");

        await using var stream = new MemoryStream(jpegWithExif);
        var result = await processor.ValidateAndNormalizeAsync(stream, jpegWithExif.Length, "image/jpeg");

        result.IsSuccess.Should().BeTrue();
        var outputText = Encoding.ASCII.GetString(result.Data!.Content);
        outputText.Should().NotContain("GPS_SECRET_COORDINATES_CAMERA_MODEL");
        HasJpegApp1Marker(result.Data.Content).Should().BeFalse();
    }

    [Fact]
    public async Task SkiaAvatarImageProcessor_RejectsInvalidMagicBytesMimeTypesAndOversizedFiles()
    {
        var processor = new SkiaAvatarImageProcessor();

        // Spoofed Content-Type wrapping plain text
        var textBytes = Encoding.UTF8.GetBytes("not an image at all");
        await using (var textStream = new MemoryStream(textBytes))
        {
            var spoofed = await processor.ValidateAndNormalizeAsync(textStream, textBytes.Length, "image/jpeg");
            spoofed.Outcome.Should().Be(ServiceOutcome.BadRequest);
        }

        // Valid JPEG bytes with disallowed MIME type
        var jpegBytes = CreateEncodedImage(64, 64, SKEncodedImageFormat.Jpeg);
        await using (var jpegStream = new MemoryStream(jpegBytes))
        {
            var wrongMime = await processor.ValidateAndNormalizeAsync(jpegStream, jpegBytes.Length, "image/gif");
            wrongMime.Outcome.Should().Be(ServiceOutcome.BadRequest);
        }

        // Oversized (> 2 MB)
        var oversizedLength = AvatarUploadConstraints.MaxFileSizeBytes + 1;
        await using (var smallStream = new MemoryStream(jpegBytes))
        {
            var oversized = await processor.ValidateAndNormalizeAsync(smallStream, oversizedLength, "image/jpeg");
            oversized.Outcome.Should().Be(ServiceOutcome.BadRequest);
        }

        // Empty
        await using (var emptyStream = new MemoryStream())
        {
            var empty = await processor.ValidateAndNormalizeAsync(emptyStream, 0, "image/jpeg");
            empty.Outcome.Should().Be(ServiceOutcome.BadRequest);
        }
    }

    [Fact]
    public async Task AccountProfileService_UploadAndDeleteAvatar_CleansUpReplacedAndDeletedFiles()
    {
        var userId = Guid.NewGuid();
        var storage = new RecordingFileStorageService();
        var processor = new StubImageProcessor();
        var gateway = new RecordingIdentityGateway(new AccountUserInfo(
            userId,
            "mari@rideshare.ee",
            "Mari",
            "Tamm",
            null,
            "en",
            DateTime.UtcNow,
            true,
            false,
            null,
            AvatarUrl: "/api/uploads/avatars/old-avatar.jpg"));

        var profileService = new AccountProfileService(
            gateway,
            new StubSessionService(),
            new StubSessionRevocationService(),
            new StubReviewService(),
            new StubUnitOfWork(),
            new StubEmailSender(),
            new StubFrontendUrlProvider(),
            avatarImageProcessor: processor,
            fileStorageService: storage);

        await using var uploadStream = new MemoryStream([1, 2, 3]);
        var uploadResult = await profileService.UploadAvatarAsync(userId, uploadStream, 3, "image/jpeg");

        uploadResult.IsSuccess.Should().BeTrue();
        uploadResult.Data!.AvatarUrl.Should().StartWith("https://rideshare.test/api/uploads/avatars/");
        gateway.CurrentUser!.AvatarUrl.Should().StartWith("/api/uploads/avatars/");
        gateway.CurrentUser.AvatarUrl.Should().NotContain("https://");
        storage.DeletedKeys.Should().ContainSingle().Which.Should().Be("/api/uploads/avatars/old-avatar.jpg");

        var deleteResult = await profileService.DeleteAvatarAsync(userId);
        deleteResult.IsSuccess.Should().BeTrue();
        storage.DeletedKeys.Should().Contain(k => k.StartsWith("/api/uploads/avatars/", StringComparison.Ordinal) && k != "/api/uploads/avatars/old-avatar.jpg");
        gateway.CurrentUser!.AvatarUrl.Should().BeNull();
    }

    [Fact]
    public async Task AccountPrivacyService_DeleteProfile_DeletesStoredAvatarFile()
    {
        var userId = Guid.NewGuid();
        var storage = new RecordingFileStorageService();
        var gateway = new RecordingIdentityGateway(new AccountUserInfo(
            userId,
            "mari@rideshare.ee",
            "Mari",
            "Tamm",
            null,
            "en",
            DateTime.UtcNow,
            true,
            false,
            null,
            AvatarUrl: "/api/uploads/avatars/profile-to-delete.webp"));

        var privacyService = new AccountPrivacyService(
            gateway,
            new StubAccountDataExportRepository(),
            new StubUnitOfWork(),
            new StubSessionRevocationService(),
            fileStorageService: storage);

        var result = await privacyService.DeleteProfileAsync(userId);

        result.IsSuccess.Should().BeTrue();
        storage.DeletedKeys.Should().ContainSingle().Which.Should().Be("/api/uploads/avatars/profile-to-delete.webp");
        gateway.CurrentUser!.AvatarUrl.Should().BeNull();
        gateway.CurrentUser.IsDeleted.Should().BeTrue();
    }

    private LocalFileStorageService CreateStorageService(
        string publicBaseUrl = "/api/uploads",
        IHttpContextAccessor? httpContextAccessor = null,
        IFrontendUrlProvider? frontendUrlProvider = null)
    {
        var options = Options.Create(new FileStorageOptions
        {
            Provider = FileStorageOptions.LocalProvider,
            LocalPath = _tempRoot,
            PublicBaseUrl = publicBaseUrl
        });
        return new LocalFileStorageService(
            options,
            new StubHostEnvironment(_tempRoot),
            httpContextAccessor,
            frontendUrlProvider);
    }

    private static byte[] CreateEncodedImage(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    private static byte[] InjectJpegExifApp1Segment(byte[] jpegBytes, string payloadAscii)
    {
        var payload = Encoding.ASCII.GetBytes(payloadAscii);
        var segmentLength = payload.Length + 2;
        using var ms = new MemoryStream();
        ms.Write(jpegBytes, 0, 2); // SOI (FF D8)
        ms.WriteByte(0xFF);
        ms.WriteByte(0xE1); // APP1
        ms.WriteByte((byte)(segmentLength >> 8));
        ms.WriteByte((byte)(segmentLength & 0xFF));
        ms.Write(payload, 0, payload.Length);
        ms.Write(jpegBytes, 2, jpegBytes.Length - 2);
        return ms.ToArray();
    }

    private static bool HasJpegApp1Marker(byte[] jpegBytes)
    {
        for (var i = 0; i < jpegBytes.Length - 1; i++)
        {
            if (jpegBytes[i] == 0xFF && jpegBytes[i + 1] == 0xE1)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class StubHostEnvironment(string rootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "RideShare.UnitTests";
        public string ContentRootPath { get; set; } = rootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class RecordingFileStorageService : IFileStorageService
    {
        public List<string> DeletedKeys { get; } = [];

        public Task<StoredFileResult> SaveAsync(
            Stream content,
            string contentType,
            string fileExtension,
            string? category = null,
            CancellationToken cancellationToken = default)
        {
            var key = $"{category ?? "avatars"}/{Guid.NewGuid():N}{fileExtension}";
            var persistedPath = $"/api/uploads/{key}";
            return Task.FromResult(new StoredFileResult(key, $"https://rideshare.test{persistedPath}", persistedPath));
        }

        public Task DeleteAsync(string? fileUrlOrKey, CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrWhiteSpace(fileUrlOrKey))
            {
                DeletedKeys.Add(fileUrlOrKey);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class StubImageProcessor : IAvatarImageProcessor
    {
        public Task<ServiceResult<ProcessedAvatarImage>> ValidateAndNormalizeAsync(
            Stream? content,
            long length,
            string? declaredContentType,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(ServiceResult.Ok(new ProcessedAvatarImage([0xFF, 0xD8, 0xFF, 0xD9], "image/jpeg", ".jpg")));
    }

    private sealed class RecordingIdentityGateway(AccountUserInfo user) : IIdentityAccountGateway
    {
        public AccountUserInfo? CurrentUser { get; private set; } = user;

        public Task<AccountUserInfo?> FindByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(CurrentUser?.Id == userId ? CurrentUser : null);

        public Task<ServiceResult<UpdateAvatarUrlOutcome>> UpdateAvatarUrlAsync(
            Guid userId,
            string? avatarUrl,
            DateTime modifiedAtUtc,
            CancellationToken cancellationToken = default)
        {
            var previous = CurrentUser?.AvatarUrl;
            if (CurrentUser != null)
            {
                CurrentUser = CurrentUser with { AvatarUrl = avatarUrl };
            }

            return Task.FromResult(ServiceResult.Ok(new UpdateAvatarUrlOutcome(previous)));
        }

        public Task<AccountUserInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PasswordSignInOutcome> CheckPasswordSignInAsync(Guid userId, string password, bool lockoutOnFailure, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsLockedOutAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<AccountUserInfo>> CreateUserAsync(RegisterAccountInput input, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<UpdateIdentityProfileOutcome>> UpdateProfileAsync(UpdateIdentityProfileInput input, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<AccountUserInfo>> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> GeneratePasswordResetTokenAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<Guid>> ResetPasswordByEmailAsync(string email, string token, string newPassword, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string?> GenerateEmailConfirmationTokenAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> ConfirmEmailByEmailAsync(string email, string token, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> SoftDeleteAndAnonymizeAsync(Guid userId, string anonymizedEmail, DateTime deletedAtUtc, CancellationToken cancellationToken = default)
        {
            if (CurrentUser != null)
            {
                CurrentUser = CurrentUser with { Email = anonymizedEmail, AvatarUrl = null, IsDeleted = true };
            }

            return Task.FromResult(ServiceResult.Ok());
        }
    }

    private sealed class StubAccountDataExportRepository : IAccountDataExportRepository
    {
        public Task<AccountDataExportModel?> GetUserDataExportAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult<AccountDataExportModel?>(null);
    }

    private sealed class StubSessionService : ISessionService
    {
        public Task<ServiceResult> LogoutAsync(RideShare.Application.DTOs.Identity.LogoutRequest? dto, Guid? authenticatedUserId, Guid? authenticatedSessionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<PagedResult<RideShare.Application.DTOs.Identity.SessionModel>>> GetSessionsAsync(Guid userId, Guid? currentSessionId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> RevokeOtherSessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Identity.JwtResponse> CreateSessionAsync(Guid userId, string deviceName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubSessionRevocationService : ISessionRevocationService
    {
        public Task RevokeAllUserSessionsPersistenceAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RevokeSessionFamilyPersistenceAsync(Guid userId, Guid sessionFamilyId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RevokeAllUserSessionsAsync(Guid userId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RevokeSessionFamilyAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RevokeOtherSessionsAsync(Guid userId, Guid currentSessionFamilyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectUserAsync(Guid userId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectUserSafelyAsync(Guid userId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectSessionFamilyAsync(Guid userId, Guid sessionFamilyId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubReviewService : IReviewService
    {
        public Task<ServiceResult<RideShare.Application.DTOs.Review.ReviewModel>> CreateAsync(RideShare.Application.DTOs.Review.CreateReviewRequest request, Guid reviewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<RideShare.Application.DTOs.Review.UserRatingSummaryModel>> GetForUserAsync(Guid userId, int page = PaginationParams.DefaultPage, int pageSize = PaginationParams.DefaultPageSize, Guid? viewerUserId = null, RideShare.Application.DTOs.Review.ReviewRoleFilter? role = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult<(double?, int)>((null, 0));
    }

    private sealed class StubUnitOfWork : IUnitOfWork
    {
        public ILocationRepository Locations => throw new NotSupportedException();
        public IVehicleRepository Vehicles => throw new NotSupportedException();
        public ITransportNeedRepository TransportNeeds => throw new NotSupportedException();
        public ITransportOfferRepository TransportOffers => new StubTransportOfferRepository();
        public ITransportRepository Transports => throw new NotSupportedException();
        public IChatMessageRepository ChatMessages => throw new NotSupportedException();
        public INotificationRepository Notifications => throw new NotSupportedException();
        public INotificationPreferenceRepository NotificationPreferences => new StubNotificationPreferenceRepository();
        public IDepartureReminderLogRepository DepartureReminderLogs => throw new NotSupportedException();
        public ITripShareRepository TripShares => new StubTripShareRepository();
        public IUserDeviceRepository UserDevices => throw new NotSupportedException();
        public IReviewRepository Reviews => throw new NotSupportedException();
        public IReportRepository Reports => throw new NotSupportedException();
        public IFaqRepository Faqs => throw new NotSupportedException();
        public ISavedAlertRepository SavedAlerts => new StubSavedAlertRepository();
        public IUserBlockRepository UserBlocks => new StubUserBlockRepository();
        public IUserRepository Users => new StubUserRepository();
        public IRefreshTokenRepository RefreshTokens => throw new NotSupportedException();
        public RideShare.Domain.Entities.Schedule AddSchedule(RideShare.Domain.Entities.Schedule schedule) => throw new NotSupportedException();
        public void Detach(object entity) { }
        public void ClearChangeTracker() { }
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult> ExecuteInTransactionAsync(Func<CancellationToken, Task<ServiceResult>> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<ServiceResult<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<ServiceResult<T>>> action, CancellationToken cancellationToken = default) where T : notnull => action(cancellationToken);
    }

    private sealed class StubUserRepository : IUserRepository
    {
        public Task<PublicUserBasicInfo?> GetPublicProfileInfoAsync(Guid userId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    private sealed class StubTransportOfferRepository : ITransportOfferRepository
    {
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, RideShare.Application.DTOs.Ad.AdFilterParams? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, int page, int pageSize, RideShare.Application.DTOs.Ad.AdFilterParams? filter, Guid? excludeUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveAdsAsync(Guid? filterUserId, Guid? viewerUserId, RideShare.Application.DTOs.Ad.AdFilterParams? filter = null, Guid? excludeUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, int>> CountActiveAdsByAlertIdsAsync(Guid viewerUserId, IReadOnlyCollection<Guid> alertIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetPagedUserAdsAsync(Guid userId, int page, int pageSize, string? status = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<RideShare.Application.DTOs.Ad.TransportAdListModel>> GetLatestActiveAdsAsync(int count, Guid? viewerUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.TransportOffer.TransportOfferModel?> GetDtoByIdAsync(Guid id, Guid? viewerUserId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Domain.Entities.TransportOffer?> GetActiveEntityByIdAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Domain.Entities.TransportOffer?> GetActiveEntityForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Domain.Entities.TransportOffer?> GetActiveEntityForDeleteAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Domain.Entities.TransportOffer?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LockForUpdateAsync(RideShare.Domain.Entities.TransportOffer offer, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<RideShare.Domain.Entities.TransportOffer?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<RideShare.Domain.Entities.TransportOffer>> GetFutureByScheduleForDeleteAsync(Guid scheduleId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<RideShare.Domain.Entities.TransportOffer>> GetFutureOpenAdsForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<RideShare.Domain.Entities.TransportOffer>>([]);
        public Task<bool> ExistsAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public RideShare.Domain.Entities.TransportOffer Add(RideShare.Domain.Entities.TransportOffer transportOffer) => throw new NotSupportedException();
        public void Update(RideShare.Domain.Entities.TransportOffer transportOffer) { }
        public void Remove(RideShare.Domain.Entities.TransportOffer transportOffer) { }
        public void RemoveRange(IEnumerable<RideShare.Domain.Entities.TransportOffer> transportOffers) { }
        public void RemoveStopLocations(IEnumerable<RideShare.Domain.Entities.TransportOfferStop> stopLocations) { }
    }

    private sealed class StubSavedAlertRepository : ISavedAlertRepository
    {
        public Task<PagedResult<RideShare.Application.DTOs.Alert.SavedAlertModel>> GetPagedByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<SavedAlertSnapshot>> GetPagedSnapshotsByUserAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Alert.SavedAlertModel?> GetDtoByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SavedAlertSnapshot?> GetSnapshotByIdAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Domain.Entities.SavedAlert?> GetByIdForUpdateAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Domain.Entities.SavedAlert?> GetByIdForDeleteAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> CountActiveByUserAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SavedAlertMatchCandidate>> GetMatchingCandidatesAsync(RideShare.Domain.Enums.EAlertAdType targetAdType, Guid posterUserId, string originCity, string destinationCity, decimal price, int seatOrPersonCount, DateTime minStartAtUtc, DateTime maxStartAtUtc, RideShare.Domain.Enums.ELuggageSize? luggageSize = null, bool? petsAllowed = null, bool? smokingAllowed = null, bool? flexiblePickup = null, IReadOnlyList<RideShare.Application.Helpers.RouteStopInfo>? stopLocations = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public RideShare.Domain.Entities.SavedAlert Add(RideShare.Domain.Entities.SavedAlert entity) => throw new NotSupportedException();
        public void Remove(RideShare.Domain.Entities.SavedAlert entity) => throw new NotSupportedException();
    }

    private sealed class StubUserBlockRepository : IUserBlockRepository
    {
        public Task<PagedResult<RideShare.Application.DTOs.Identity.BlockedUserModel>> GetPagedByBlockerAsync(Guid blockerId, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Identity.BlockedUserModel?> GetDtoByIdAsync(Guid id, Guid blockerId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Domain.Entities.UserBlock?> GetActiveBlockAsync(Guid blockerId, Guid targetId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> IsBlockedAsync(Guid blockerId, Guid blockedUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlySet<Guid>> GetMutuallyBlockedUserIdsAsync(Guid actingUserId, IReadOnlyCollection<Guid> candidateUserIds, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> ActiveUserExistsAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public RideShare.Domain.Entities.UserBlock Add(RideShare.Domain.Entities.UserBlock userBlock) => throw new NotSupportedException();
        public void Remove(RideShare.Domain.Entities.UserBlock userBlock) => throw new NotSupportedException();
    }

    private sealed class StubNotificationPreferenceRepository : INotificationPreferenceRepository
    {
        public Task<IReadOnlyList<RideShare.Domain.Entities.UserNotificationPreference>> GetAllForUserReadOnlyAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<RideShare.Domain.Entities.UserNotificationPreference>> GetAllForUserForUpdateAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<NotificationChannelPreference> GetEffectivePreferenceAsync(Guid userId, RideShare.Domain.Enums.ENotificationType type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, NotificationChannelPreference>> GetEffectivePreferencesAsync(IReadOnlyCollection<Guid> userIds, RideShare.Domain.Enums.ENotificationType type, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public RideShare.Domain.Entities.UserNotificationPreference Add(RideShare.Domain.Entities.UserNotificationPreference preference) => throw new NotSupportedException();
        public Task<int> SoftDeleteByUserIdAsync(Guid userId, DateTime deletedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<string?> GetDepartureReminderMinutesRawAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task UpdateDepartureReminderMinutesRawAsync(Guid userId, string serializedMinutes, DateTime modifiedAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubTripShareRepository : ITripShareRepository
    {
        public Task<RideShare.Domain.Entities.TripShare?> GetActiveByTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RideShare.Application.DTOs.Transport.PublicTripShareModel?> GetPublicByTokenAsync(string token, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> RevokeActiveForTransportAndUserAsync(Guid transportId, Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> RevokeAllForUserAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<int> ExpireActiveForTransportsAsync(IReadOnlyCollection<Guid> transportIds, DateTime maxExpiresAtUtc, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public RideShare.Domain.Entities.TripShare Add(RideShare.Domain.Entities.TripShare share) => throw new NotSupportedException();
    }

    private sealed class StubEmailSender : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubFrontendUrlProvider : IFrontendUrlProvider
    {
        public string BaseUrl => "https://rideshare.test";
        public string BuildUrl(string relativePath, params (string Key, string Value)[] queryParameters) => "https://rideshare.test";
    }
}