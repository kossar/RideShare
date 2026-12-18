using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.IntegrationTests.Factories;
using RideShare.IntegrationTests.Helpers;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class TravelerProfileIntegrationTests : IClassFixture<RideShareWebApplicationFactory>
{
    private static readonly JsonSerializerOptions CaseInsensitiveJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly RideShareWebApplicationFactory _factory;

    public TravelerProfileIntegrationTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<(HttpClient Client, Guid UserId)> RegisterAndConfirmUserAsync(
        string email,
        string firstName,
        string lastName,
        string? phoneNumber = null)
    {
        var client = CreateClient();
        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = phoneNumber
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        await _factory.ConfirmUserEmailAsync(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);
        return (client, jwt.UserId);
    }

    [Fact]
    public async Task UpdateProfile_PersistsAndClearsTravelerAttributes_AndValidatesInputs()
    {
        var email = $"traveler-{Guid.NewGuid():N}@rideshare.ee";
        var (client, _) = await RegisterAndConfirmUserAsync(email, "Kertu", "Kask", "+372 5551 0000");
        using var _ = client;

        // 1. Update with sanitized bio, vibe enums, and mixed-case/duplicate ISO 639-1 codes
        var putResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Kertu",
            LastName = "Kask",
            Email = email,
            PhoneNumber = "+372 5551 0000",
            Bio = "  <b>Tallinn-Tartu</b>\r\ncommuter\u0007  ",
            Chattiness = "moderate",
            MusicPreference = "OpenToRequests",
            SpokenLanguages = ["ET", "en", "et", "FI"]
        });
        putResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await putResp.Content.ReadFromJsonAsync<UserProfile>())!;
        updated.Bio.Should().Be("Tallinn-Tartu\ncommuter");
        updated.Chattiness.Should().Be("Moderate");
        updated.MusicPreference.Should().Be("OpenToRequests");
        updated.SpokenLanguages.Should().Equal("et", "en", "fi");

        // 2. GET /api/v1/Account/Profile and ExportData reflect persisted values
        var fetched = (await client.GetFromJsonAsync<UserProfile>("api/v1/Account/Profile"))!;
        fetched.Bio.Should().Be("Tallinn-Tartu\ncommuter");
        fetched.Chattiness.Should().Be("Moderate");
        fetched.MusicPreference.Should().Be("OpenToRequests");
        fetched.SpokenLanguages.Should().Equal("et", "en", "fi");

        var export = (await client.GetFromJsonAsync<AccountDataExportModel>("api/v1/Account/ExportData"))!;
        export.Profile.Bio.Should().Be("Tallinn-Tartu\ncommuter");
        export.Profile.Chattiness.Should().Be("Moderate");
        export.Profile.MusicPreference.Should().Be("OpenToRequests");
        export.Profile.SpokenLanguages.Should().Equal("et", "en", "fi");

        // 3. Invalid inputs return 400 ValidationProblemDetails
        var badBioResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Kertu",
            LastName = "Kask",
            Email = email,
            Bio = new string('x', 301)
        });
        badBioResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var badBioProblem = await badBioResp.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        badBioProblem!.Errors.Should().ContainKey("bio");

        var badChattinessResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Kertu",
            LastName = "Kask",
            Email = email,
            Chattiness = "Loud"
        });
        badChattinessResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var badLangResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Kertu",
            LastName = "Kask",
            Email = email,
            SpokenLanguages = ["et", "zz"]
        });
        badLangResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Clearing fields sets them back to null / empty
        var clearResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Kertu",
            LastName = "Kask",
            Email = email,
            Bio = "   ",
            Chattiness = null,
            MusicPreference = null,
            SpokenLanguages = []
        });
        clearResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cleared = (await clearResp.Content.ReadFromJsonAsync<UserProfile>())!;
        cleared.Bio.Should().BeNull();
        cleared.Chattiness.Should().BeNull();
        cleared.MusicPreference.Should().BeNull();
        cleared.SpokenLanguages.Should().BeEmpty();
    }

    [Fact]
    public async Task PublicProfileAndPosterContactModel_ExposeTravelerAttributes_WhilePreservingPiiGating()
    {
        var driverEmail = $"driver-vibe-{Guid.NewGuid():N}@rideshare.ee";
        var passengerEmail = $"pax-vibe-{Guid.NewGuid():N}@rideshare.ee";
        var (driver, driverId) = await RegisterAndConfirmUserAsync(driverEmail, "Mikk", "SalajaneNimi", "+372 5559 1111");
        using var _d = driver;
        var (passenger, _) = await RegisterAndConfirmUserAsync(passengerEmail, "Liis", "ReisijaNimi", "+372 5559 2222");
        using var _p = passenger;
        using var anon = CreateClient();

        (await driver.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mikk",
            LastName = "SalajaneNimi",
            Email = driverEmail,
            PhoneNumber = "+372 5559 1111",
            Bio = "Early morning driver, smooth playlists.",
            Chattiness = "Chatty",
            MusicPreference = "DriversChoice",
            SpokenLanguages = ["et", "en", "de"]
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await passenger.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Liis",
            LastName = "ReisijaNimi",
            Email = passengerEmail,
            PhoneNumber = "+372 5559 2222",
            Bio = "Working remotely on rides.",
            Chattiness = "Quiet",
            MusicPreference = "NoMusic",
            SpokenLanguages = ["et", "fi"]
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // 1. Public profile with 0 reviews still exposes non-PII traveler attributes and keeps PII absent
        var publicResp = await anon.GetAsync($"api/v1/Users/{driverId}/public-profile");
        publicResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var publicRaw = await publicResp.Content.ReadAsStringAsync();
        publicRaw.Should().NotContain("SalajaneNimi");
        publicRaw.Should().NotContain("5559 1111");
        publicRaw.Should().NotContain(driverEmail);

        var publicProfile = JsonSerializer.Deserialize<PublicUserProfileModel>(
            publicRaw,
            CaseInsensitiveJsonOptions)!;
        publicProfile.ReviewCount.Should().Be(0);
        publicProfile.Bio.Should().Be("Early morning driver, smooth playlists.");
        publicProfile.Chattiness.Should().Be("Chatty");
        publicProfile.MusicPreference.Should().Be("DriversChoice");
        publicProfile.SpokenLanguages.Should().Equal("et", "en", "de");

        // 2. Offer & Need PosterContactModel expose traveler attributes while keeping Email/PhoneNumber/LastName PII-gated
        var offerCreate = await driver.PostAsJsonAsync("api/v1/TransportOffers", new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "V60", Number = "123XYZ" },
            AvailableSeatCount = 3,
            Price = 14m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        offerCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOffer = (await offerCreate.Content.ReadFromJsonAsync<TransportOfferModel>())!;

        var anonOffer = (await anon.GetFromJsonAsync<TransportOfferModel>($"api/v1/TransportOffers/{createdOffer.Id}"))!;
        anonOffer.Poster.Should().NotBeNull();
        anonOffer.Poster!.FirstName.Should().Be("Mikk");
        anonOffer.Poster.LastName.Should().BeNull();
        anonOffer.Poster.Email.Should().BeNull();
        anonOffer.Poster.PhoneNumber.Should().BeNull();
        anonOffer.Poster.Bio.Should().Be("Early morning driver, smooth playlists.");
        anonOffer.Poster.Chattiness.Should().Be("Chatty");
        anonOffer.Poster.MusicPreference.Should().Be("DriversChoice");
        anonOffer.Poster.SpokenLanguages.Should().Equal("et", "en", "de");

        var needCreate = await passenger.PostAsJsonAsync("api/v1/TransportNeeds", new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 2" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 2" },
            PersonCount = 1,
            Price = 12m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(3)
        });
        needCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdNeed = (await needCreate.Content.ReadFromJsonAsync<TransportNeedModel>())!;

        var anonNeed = (await anon.GetFromJsonAsync<TransportNeedModel>($"api/v1/TransportNeeds/{createdNeed.Id}"))!;
        anonNeed.Poster.Should().NotBeNull();
        anonNeed.Poster!.LastName.Should().BeNull();
        anonNeed.Poster.Email.Should().BeNull();
        anonNeed.Poster.PhoneNumber.Should().BeNull();
        anonNeed.Poster.Bio.Should().Be("Working remotely on rides.");
        anonNeed.Poster.Chattiness.Should().Be("Quiet");
        anonNeed.Poster.MusicPreference.Should().Be("NoMusic");
        anonNeed.Poster.SpokenLanguages.Should().Equal("et", "fi");

        // 3. Match Submitter PosterContactModel exposes traveler attributes while gating Email/PhoneNumber until Accepted
        var matchResp = await passenger.PostAsJsonAsync($"api/v1/Transports/request-for-offer/{createdOffer.Id}", new RequestForOfferRequest
        {
            PersonCount = 1,
            Price = 14m
        });
        matchResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var offerMatches = (await driver.GetFromJsonAsync<PagedResult<TransportMatchModel>>(
            $"api/v1/Transports/for-offer/{createdOffer.Id}"))!;
        var submitter = offerMatches.Items.Should().ContainSingle().Subject.Submitter!;
        submitter.ContactUnlocked.Should().BeFalse();
        submitter.Email.Should().BeNull();
        submitter.PhoneNumber.Should().BeNull();
        submitter.Bio.Should().Be("Working remotely on rides.");
        submitter.Chattiness.Should().Be("Quiet");
        submitter.MusicPreference.Should().Be("NoMusic");
        submitter.SpokenLanguages.Should().Equal("et", "fi");
    }
}