using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.Interfaces;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using SkiaSharp;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AccountAvatarTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AccountAvatarTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<(string Token, Guid UserId)> RegisterAndConfirmUserAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mari",
            LastName = "Tamm"
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = (await response.Content.ReadFromJsonAsync<JwtResponse>())!;
        await _factory.ConfirmUserEmailAsync(email);
        return (jwt.Token, jwt.UserId);
    }

    [Fact]
    public async Task AvatarEndpoints_RequireAuthentication()
    {
        using var client = CreateClient();

        using var form = CreateFileContent(CreateEncodedImage(64, 64, SKEncodedImageFormat.Png), "avatar.png", "image/png");
        var postResponse = await client.PostAsync("api/v1/Account/Avatar", form);
        postResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var deleteResponse = await client.DeleteAsync("api/v1/Account/Avatar");
        deleteResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UploadAvatar_NormalizesImageStripsExif_SurfacesAcrossProfileAndAds_AndCleansUpOldFile()
    {
        using var client = CreateClient();
        var email = $"avatar-e2e-{Guid.NewGuid():N}@rideshare.ee";
        var (token, userId) = await RegisterAndConfirmUserAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. Upload oversized-dimension JPEG with EXIF APP1 segment
        var rawJpeg = CreateEncodedImage(1024, 512, SKEncodedImageFormat.Jpeg);
        var jpegWithExif = InjectJpegExifApp1Segment(rawJpeg, "Exif\0\0PRIVATE_GPS_LAT_59_LON_24");
        using var firstUploadForm = CreateFileContent(jpegWithExif, "../../evil-name.jpg", "image/jpeg");

        var firstResponse = await client.PostAsync("api/v1/Account/Avatar", firstUploadForm);
        firstResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstAvatar = (await firstResponse.Content.ReadFromJsonAsync<AvatarResponse>())!;
        Uri.TryCreate(firstAvatar.AvatarUrl, UriKind.Absolute, out var firstAvatarUri).Should().BeTrue();
        firstAvatarUri!.Scheme.Should().BeOneOf(Uri.UriSchemeHttp, Uri.UriSchemeHttps);
        firstAvatarUri.AbsolutePath.Should().StartWith("/api/uploads/avatars/");
        firstAvatar.AvatarUrl.Should().NotContain("evil-name");

        // Served publicly at the returned absolute URL with nosniff header, normalized <= 512x512, and EXIF stripped
        using var anonClient = CreateClient();
        var servedResponse = await anonClient.GetAsync(firstAvatar.AvatarUrl);
        servedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        servedResponse.Headers.TryGetValues("X-Content-Type-Options", out var nosniff).Should().BeTrue();
        nosniff.Should().Contain("nosniff");
        var servedBytes = await servedResponse.Content.ReadAsByteArrayAsync();
        Encoding.ASCII.GetString(servedBytes).Should().NotContain("PRIVATE_GPS_LAT_59_LON_24");
        using (var decoded = SKBitmap.Decode(servedBytes))
        {
            decoded.Should().NotBeNull();
            decoded!.Width.Should().BeLessThanOrEqualTo(512);
            decoded.Height.Should().BeLessThanOrEqualTo(512);
        }

        // 2. Verify AvatarUrl on UserProfile, PublicUserProfileModel, AccountDataExportModel, and TransportNeed / list
        var profile = (await (await client.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>())!;
        profile.AvatarUrl.Should().Be(firstAvatar.AvatarUrl);

        var publicProfile = (await (await anonClient.GetAsync($"api/v1/Users/{userId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>())!;
        publicProfile.AvatarUrl.Should().Be(firstAvatar.AvatarUrl);

        var export = (await (await client.GetAsync("api/v1/Account/ExportData"))
            .Content.ReadFromJsonAsync<AccountDataExportModel>())!;
        export.Profile.AvatarUrl.Should().Be(firstAvatar.AvatarUrl);

        var needResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            PersonCount = 1,
            Price = 10,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdNeed = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;
        createdNeed.Poster.Should().NotBeNull();
        createdNeed.Poster!.AvatarUrl.Should().Be(firstAvatar.AvatarUrl);

        var listResp = await anonClient.GetAsync("api/v1/TransportNeeds?page=1&pageSize=20");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var pagedNeeds = (await listResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>())!;
        pagedNeeds.Items.Should().Contain(i => i.Id == createdNeed.Id && i.PosterAvatarUrl == firstAvatar.AvatarUrl);

        // 3. Upload a replacement PNG avatar -> old JPEG file is deleted from disk
        var pngBytes = CreateEncodedImage(128, 128, SKEncodedImageFormat.Png);
        using var secondUploadForm = CreateFileContent(pngBytes, "avatar.png", "image/png");
        var secondResponse = await client.PostAsync("api/v1/Account/Avatar", secondUploadForm);
        secondResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondAvatar = (await secondResponse.Content.ReadFromJsonAsync<AvatarResponse>())!;
        secondAvatar.AvatarUrl.Should().NotBe(firstAvatar.AvatarUrl);
        Uri.TryCreate(secondAvatar.AvatarUrl, UriKind.Absolute, out var secondAvatarUri).Should().BeTrue();
        secondAvatarUri!.AbsolutePath.Should().StartWith("/api/uploads/avatars/");
        secondAvatar.AvatarUrl.Should().EndWith(".png");

        var oldFileFetch = await anonClient.GetAsync(firstAvatar.AvatarUrl);
        oldFileFetch.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var newFileFetch = await anonClient.GetAsync(secondAvatar.AvatarUrl);
        newFileFetch.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. DELETE /api/v1/Account/Avatar removes file and clears AvatarUrl
        var deleteResp = await client.DeleteAsync("api/v1/Account/Avatar");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var deletedFileFetch = await anonClient.GetAsync(secondAvatar.AvatarUrl);
        deletedFileFetch.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var profileAfterDelete = (await (await client.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>())!;
        profileAfterDelete.AvatarUrl.Should().BeNull();
    }

    [Fact]
    public async Task UploadAvatar_RejectsInvalidMagicBytesInvalidMimeAndOversizedFiles_With400ProblemDetails()
    {
        using var client = CreateClient();
        var email = $"avatar-invalid-{Guid.NewGuid():N}@rideshare.ee";
        var (token, _) = await RegisterAndConfirmUserAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. Spoofed MIME (image/jpeg) with plain text bytes
        using var spoofedForm = CreateFileContent(Encoding.UTF8.GetBytes("hello world"), "fake.jpg", "image/jpeg");
        var spoofedResp = await client.PostAsync("api/v1/Account/Avatar", spoofedForm);
        spoofedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        spoofedResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
        var spoofedProblem = await spoofedResp.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        spoofedProblem.Should().NotBeNull();

        // 2. Disallowed MIME type (text/plain)
        var validPng = CreateEncodedImage(32, 32, SKEncodedImageFormat.Png);
        using var badMimeForm = CreateFileContent(validPng, "avatar.txt", "text/plain");
        var badMimeResp = await client.PostAsync("api/v1/Account/Avatar", badMimeForm);
        badMimeResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        badMimeResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        // 3. Oversized payload (> 2 MB)
        var oversizedBytes = new byte[AvatarUploadConstraints.MaxFileSizeBytes + 128];
        oversizedBytes[0] = 0xFF;
        oversizedBytes[1] = 0xD8;
        oversizedBytes[2] = 0xFF;
        using var oversizedForm = CreateFileContent(oversizedBytes, "huge.jpg", "image/jpeg");
        var oversizedResp = await client.PostAsync("api/v1/Account/Avatar", oversizedForm);
        oversizedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        oversizedResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        // 4. Empty form without file
        using var emptyForm = new MultipartFormDataContent();
        var missingResp = await client.PostAsync("api/v1/Account/Avatar", emptyForm);
        missingResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        missingResp.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task UploadAvatar_RejectsPayloadExceedingRequestSizeLimit_With413ProblemDetails()
    {
        using var client = CreateClient();
        var email = $"avatar-too-large-{Guid.NewGuid():N}@rideshare.ee";
        var (token, _) = await RegisterAndConfirmUserAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var oversizedBytes = new byte[(10 * 1024 * 1024) + 1024];
        oversizedBytes[0] = 0xFF;
        oversizedBytes[1] = 0xD8;
        oversizedBytes[2] = 0xFF;
        using var oversizedForm = CreateFileContent(oversizedBytes, "oversized-camera-photo.jpg", "image/jpeg");

        var response = await client.PostAsync("api/v1/Account/Avatar", oversizedForm);
        var json = await AssertProblemDetailsAsync(response, HttpStatusCode.RequestEntityTooLarge, ApiErrorCodes.PayloadTooLarge);
        json.GetProperty("title").GetString().Should().Be("The request payload is too large.");
    }

    [Fact]
    public async Task UploadAvatar_RejectsMalformedMultipartAndUnsupportedMediaType_With400And415ProblemDetails()
    {
        using var client = CreateClient();
        var email = $"avatar-malformed-{Guid.NewGuid():N}@rideshare.ee";
        var (token, _) = await RegisterAndConfirmUserAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. Multipart request missing boundary
        using var missingBoundaryContent = new ByteArrayContent(Encoding.UTF8.GetBytes("not-a-valid-multipart-body"));
        missingBoundaryContent.Headers.ContentType = new MediaTypeHeaderValue("multipart/form-data");
        var missingBoundaryResp = await client.PostAsync("api/v1/Account/Avatar", missingBoundaryContent);
        await AssertProblemDetailsAsync(missingBoundaryResp, HttpStatusCode.BadRequest, ApiErrorCodes.ValidationFailed);

        // 2. Truncated multipart body with boundary
        using var truncatedMultipart = new ByteArrayContent(Encoding.UTF8.GetBytes("--test-boundary\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.jpg\"\r\n\r\npartial"));
        var multipartHeader = new MediaTypeHeaderValue("multipart/form-data");
        multipartHeader.Parameters.Add(new NameValueHeaderValue("boundary", "test-boundary"));
        truncatedMultipart.Headers.ContentType = multipartHeader;
        var truncatedResp = await client.PostAsync("api/v1/Account/Avatar", truncatedMultipart);
        await AssertProblemDetailsAsync(truncatedResp, HttpStatusCode.BadRequest, ApiErrorCodes.ValidationFailed);

        // 3. Unsupported Content-Type (application/json instead of multipart/form-data)
        using var jsonContent = new StringContent("{}", Encoding.UTF8, "application/json");
        var unsupportedResp = await client.PostAsync("api/v1/Account/Avatar", jsonContent);
        await AssertProblemDetailsAsync(unsupportedResp, HttpStatusCode.UnsupportedMediaType, ApiErrorCodes.UnsupportedMediaType);
    }

    [Fact]
    public async Task DeleteProfile_CleansUpStoredAvatarFile()
    {
        using var client = CreateClient();
        var email = $"avatar-del-account-{Guid.NewGuid():N}@rideshare.ee";
        var (token, _) = await RegisterAndConfirmUserAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var webpBytes = CreateEncodedImage(96, 96, SKEncodedImageFormat.Webp);
        using var uploadForm = CreateFileContent(webpBytes, "avatar.webp", "image/webp");
        var uploadResp = await client.PostAsync("api/v1/Account/Avatar", uploadForm);
        uploadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var uploaded = (await uploadResp.Content.ReadFromJsonAsync<AvatarResponse>())!;

        using var anonClient = CreateClient();
        (await anonClient.GetAsync(uploaded.AvatarUrl)).StatusCode.Should().Be(HttpStatusCode.OK);

        var deleteProfileResp = await client.DeleteAsync("api/v1/Account/Profile");
        deleteProfileResp.StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await anonClient.GetAsync(uploaded.AvatarUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task LegacyRelativeAvatarUrl_IsResolvedToAbsoluteUrlAcrossProfileAndListings()
    {
        using var client = CreateClient();
        var email = $"avatar-legacy-{Guid.NewGuid():N}@rideshare.ee";
        var (token, userId) = await RegisterAndConfirmUserAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        const string legacyRelativePath = "/api/uploads/avatars/legacy-avatar.jpg";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.FindAsync(userId);
            user.Should().NotBeNull();
            user!.AvatarUrl = legacyRelativePath;
            await db.SaveChangesAsync();
        }

        var expectedAbsoluteUrl = $"{client.BaseAddress!.GetLeftPart(UriPartial.Authority)}{legacyRelativePath}";

        var profile = (await (await client.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>())!;
        profile.AvatarUrl.Should().Be(expectedAbsoluteUrl);

        using var anonClient = CreateClient();
        var publicProfile = (await (await anonClient.GetAsync($"api/v1/Users/{userId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>())!;
        publicProfile.AvatarUrl.Should().Be(expectedAbsoluteUrl);

        var needResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Parnu", Address = "Ruuutli 1" },
            PersonCount = 1,
            Price = 12,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdNeed = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;
        createdNeed.Poster!.AvatarUrl.Should().Be(expectedAbsoluteUrl);

        var listResp = await anonClient.GetAsync("api/v1/TransportNeeds?page=1&pageSize=20");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var pagedNeeds = (await listResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>())!;
        pagedNeeds.Items.Should().Contain(i => i.Id == createdNeed.Id && i.PosterAvatarUrl == expectedAbsoluteUrl);
    }

    [Fact]
    public async Task UploadAvatar_WithConfiguredAbsolutePublicBaseUrl_ReturnsConfiguredUrlAndPreservesLocalServingAndDelete()
    {
        using var customFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("FileStorage:PublicBaseUrl", "https://cdn.rideshare.ee/api/uploads");
        });
        using var client = customFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var email = $"avatar-cdn-{Guid.NewGuid():N}@rideshare.ee";
        var registerResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Kati",
            LastName = "Kask"
        });
        registerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = (await registerResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);

        using var uploadForm = CreateFileContent(CreateEncodedImage(64, 64, SKEncodedImageFormat.Png), "avatar.png", "image/png");
        var uploadResp = await client.PostAsync("api/v1/Account/Avatar", uploadForm);
        uploadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var uploaded = (await uploadResp.Content.ReadFromJsonAsync<AvatarResponse>())!;
        uploaded.AvatarUrl.Should().StartWith("https://cdn.rideshare.ee/api/uploads/avatars/");

        // Local static-file middleware still serves the file at the configured path
        var localPath = new Uri(uploaded.AvatarUrl).AbsolutePath;
        using var anonClient = customFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await anonClient.GetAsync(localPath)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Delete removes the local file even when the stored URL uses an external CDN host
        var deleteResp = await client.DeleteAsync("api/v1/Account/Avatar");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await anonClient.GetAsync(localPath)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UploadAvatar_WithSpoofedHostHeader_DoesNotPersistAttackerOriginIntoDatabaseOrOtherCallers()
    {
        using var client = CreateClient();
        var email = $"avatar-spoof-host-{Guid.NewGuid():N}@rideshare.ee";
        var (token, userId) = await RegisterAndConfirmUserAsync(client, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var uploadForm = CreateFileContent(CreateEncodedImage(64, 64, SKEncodedImageFormat.Png), "avatar.png", "image/png");
        using var spoofedRequest = new HttpRequestMessage(HttpMethod.Post, "api/v1/Account/Avatar")
        {
            Content = uploadForm
        };
        spoofedRequest.Headers.Host = "attacker.example";

        var uploadResp = await client.SendAsync(spoofedRequest);
        uploadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var uploaded = (await uploadResp.Content.ReadFromJsonAsync<AvatarResponse>())!;
        var uploadedPath = new Uri(uploaded.AvatarUrl).AbsolutePath;
        uploadedPath.Should().StartWith("/api/uploads/avatars/");

        // Persisted DB value must be host-independent (never containing the spoofed host)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.FindAsync(userId);
            user.Should().NotBeNull();
            user!.AvatarUrl.Should().Be(uploadedPath);
            user.AvatarUrl.Should().NotContain("attacker.example");
        }

        // Subsequent callers on the legitimate host receive the legitimate API origin, never attacker.example
        var expectedUrl = $"{client.BaseAddress!.GetLeftPart(UriPartial.Authority)}{uploadedPath}";

        var profile = (await (await client.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>())!;
        profile.AvatarUrl.Should().Be(expectedUrl);

        using var anonClient = CreateClient();
        var publicProfile = (await (await anonClient.GetAsync($"api/v1/Users/{userId}/public-profile"))
            .Content.ReadFromJsonAsync<PublicUserProfileModel>())!;
        publicProfile.AvatarUrl.Should().Be(expectedUrl);

        var needResp = await client.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Narva mnt 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Turu 2" },
            PersonCount = 1,
            Price = 15,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(4)
        });
        needResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdNeed = (await needResp.Content.ReadFromJsonAsync<TransportNeedModel>())!;
        createdNeed.Poster!.AvatarUrl.Should().Be(expectedUrl);

        var listResp = await anonClient.GetAsync("api/v1/TransportNeeds?page=1&pageSize=20");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var pagedNeeds = (await listResp.Content.ReadFromJsonAsync<PagedResult<TransportAdListModel>>())!;
        pagedNeeds.Items.Should().Contain(i => i.Id == createdNeed.Id && i.PosterAvatarUrl == expectedUrl);

        // And the legitimate URL serves 200 OK
        (await anonClient.GetAsync(expectedUrl)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static MultipartFormDataContent CreateFileContent(byte[] bytes, string fileName, string contentType)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(fileContent, "file", fileName);
        return form;
    }

    private static byte[] CreateEncodedImage(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.SeaGreen);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    private static byte[] InjectJpegExifApp1Segment(byte[] jpegBytes, string payloadAscii)
    {
        var payload = Encoding.ASCII.GetBytes(payloadAscii);
        var segmentLength = payload.Length + 2;
        using var ms = new MemoryStream();
        ms.Write(jpegBytes, 0, 2);
        ms.WriteByte(0xFF);
        ms.WriteByte(0xE1);
        ms.WriteByte((byte)(segmentLength >> 8));
        ms.WriteByte((byte)(segmentLength & 0xFF));
        ms.Write(payload, 0, payload.Length);
        ms.Write(jpegBytes, 2, jpegBytes.Length - 2);
        return ms.ToArray();
    }

    private static async Task<JsonElement> AssertProblemDetailsAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        response.StatusCode.Should().Be(expectedStatus);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.ValueKind.Should().Be(JsonValueKind.Object);
        json.GetProperty("status").GetInt32().Should().Be((int)expectedStatus);
        json.GetProperty("type").GetString().Should().StartWith("https://");
        json.GetProperty("title").GetString().Should().NotBeNullOrWhiteSpace();
        json.GetProperty("instance").GetString().Should().StartWith("/");
        json.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        json.GetProperty("correlationId").GetString().Should().NotBeNullOrWhiteSpace();
        json.GetProperty("code").GetString().Should().Be(expectedCode);

        return json;
    }
}