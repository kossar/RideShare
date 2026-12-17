using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Device;
using RideShare.Application.DTOs.Identity;
using RideShare.Domain.Identity;
using RideShare.Infrastructure.Persistence;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class AccountProfileTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;

    public AccountProfileTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> RegisterUserAsync(
        HttpClient client,
        string email,
        string? phoneNumber = "+372 5551 2345",
        string firstName = "Mari",
        string lastName = "Tamm")
    {
        var registerDto = new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = firstName,
            LastName = lastName,
            PhoneNumber = phoneNumber
        };

        var response = await client.PostAsJsonAsync("api/v1/Account/Register", registerDto);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var jwt = await response.Content.ReadFromJsonAsync<JwtResponse>();
        jwt.Should().NotBeNull();
        jwt!.Token.Should().NotBeNullOrWhiteSpace();
        return jwt.Token;
    }

    [Fact]
    public async Task ProfileEndpoints_RequireAuthentication()
    {
        using var client = CreateClient();

        var getResponse = await client.GetAsync("api/v1/Account/Profile");
        getResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var putResponse = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Anon",
            LastName = "User",
            Email = "anon@rideshare.ee"
        });
        putResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var deleteResponse = await client.DeleteAsync("api/v1/Account/Profile");
        deleteResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Register_PersistsPhoneNumber_AndGetProfileReturnsIt()
    {
        using var client = CreateClient();
        var email = $"profile-get-{Guid.NewGuid():N}@rideshare.ee";
        var token = await RegisterUserAsync(client, email, "+372 5123 4567", "Kati", "Kask");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var profileResponse = await client.GetAsync("api/v1/Account/Profile");

        profileResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = await profileResponse.Content.ReadFromJsonAsync<UserProfile>();
        profile.Should().NotBeNull();
        profile!.FirstName.Should().Be("Kati");
        profile.LastName.Should().Be("Kask");
        profile.Email.Should().Be(email);
        profile.PhoneNumber.Should().Be("+372 5123 4567");
        profile.CreatedAt.Should().BeAfter(DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task UpdateProfile_UpdatesFields_AndRejectsDuplicateEmail()
    {
        using var client = CreateClient();
        var emailA = $"profile-a-{Guid.NewGuid():N}@rideshare.ee";
        var emailB = $"profile-b-{Guid.NewGuid():N}@rideshare.ee";
        var newEmailA = $"profile-a-updated-{Guid.NewGuid():N}@rideshare.ee";

        var tokenA = await RegisterUserAsync(client, emailA, "+372 5000 0001");
        _ = await RegisterUserAsync(client, emailB, "+372 5000 0002");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenA);

        var duplicateResponse = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = emailB,
            CurrentPassword = "Password1!",
            PhoneNumber = "+372 5999 8888"
        });
        duplicateResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var updateResponse = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari-Liis",
            LastName = "Mets",
            Email = newEmailA,
            CurrentPassword = "Password1!",
            PhoneNumber = "+372 5999 8888"
        });
        updateResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var updated = await updateResponse.Content.ReadFromJsonAsync<UserProfile>();
        updated.Should().NotBeNull();
        updated!.FirstName.Should().Be("Mari-Liis");
        updated.LastName.Should().Be("Mets");
        updated.Email.Should().Be(newEmailA);
        updated.PhoneNumber.Should().Be("+372 5999 8888");
        updated.JwtResponse.Should().NotBeNull();
        updated.JwtResponse!.Token.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task UpdateProfile_EmailChangeReturnsRefreshedJwt_AndInvalidatesPreChangeTokens()
    {
        var initialEmail = $"profile-refresh-{Guid.NewGuid():N}@rideshare.ee";
        var updatedEmail = $"profile-refresh-new-{Guid.NewGuid():N}@rideshare.ee";

        using var session1Client = CreateClient();
        var registerResp = await session1Client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = initialEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mari",
            LastName = "Tamm",
            PhoneNumber = "+372 5000 0001"
        });
        registerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session1Jwt = await registerResp.Content.ReadFromJsonAsync<JwtResponse>();
        session1Jwt.Should().NotBeNull();

        using var session2Client = CreateClient();
        var loginResp = await session2Client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = initialEmail,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session2Jwt = await loginResp.Content.ReadFromJsonAsync<JwtResponse>();
        session2Jwt.Should().NotBeNull();

        session1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session1Jwt!.Token);
        session2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session2Jwt!.Token);

        // Updating profile without changing email does not rotate SecurityStamp or issue a new JwtResponse
        var sameEmailResp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = initialEmail,
            PhoneNumber = "+372 5000 0002"
        });
        sameEmailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sameEmailProfile = await sameEmailResp.Content.ReadFromJsonAsync<UserProfile>();
        sameEmailProfile!.JwtResponse.Should().BeNull();
        (await session2Client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Updating email rotates SecurityStamp and returns a refreshed JWT + refresh token
        var emailChangeResp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = updatedEmail,
            CurrentPassword = "Password1!",
            PhoneNumber = "+372 5000 0002"
        });
        emailChangeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedProfile = await emailChangeResp.Content.ReadFromJsonAsync<UserProfile>();
        updatedProfile.Should().NotBeNull();
        updatedProfile!.Email.Should().Be(updatedEmail);
        updatedProfile.JwtResponse.Should().NotBeNull();
        updatedProfile.JwtResponse!.Token.Should().NotBeNullOrWhiteSpace().And.NotBe(session1Jwt.Token);
        updatedProfile.JwtResponse.RefreshToken.Should().NotBeNullOrWhiteSpace().And.NotBe(session1Jwt.RefreshToken);

        // Pre-change tokens from both sessions are immediately rejected (401)
        (await session1Client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await session2Client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Pre-change refresh token from the other session is also rejected (401)
        session2Client.DefaultRequestHeaders.Authorization = null;
        var staleRefreshResp = await session2Client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session2Jwt.RefreshToken
        });
        staleRefreshResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Follow-up authenticated request with the refreshed JWT succeeds (200 OK)
        session1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", updatedProfile.JwtResponse.Token);
        var followUpProfileResp = await session1Client.GetAsync("api/v1/Account/Profile");
        followUpProfileResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var followUpProfile = await followUpProfileResp.Content.ReadFromJsonAsync<UserProfile>();
        followUpProfile!.Email.Should().Be(updatedEmail);

        // The refreshed refresh token also rotates cleanly
        session1Client.DefaultRequestHeaders.Authorization = null;
        var refreshResp = await session1Client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = updatedProfile.JwtResponse.RefreshToken
        });
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotatedJwt = await refreshResp.Content.ReadFromJsonAsync<JwtResponse>();
        session1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotatedJwt!.Token);
        (await session1Client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task DeleteProfile_SoftDeletesAnonymizesAndBlocksLogin()
    {
        using var client = CreateClient();
        var email = $"profile-delete-{Guid.NewGuid():N}@rideshare.ee";
        var token = await RegisterUserAsync(client, email, "+372 5777 6666", "Toomas", "Kivi");

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var deleteResponse = await client.DeleteAsync("api/v1/Account/Profile");
        deleteResponse.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var getAfterDelete = await client.GetAsync("api/v1/Account/Profile");
        getAfterDelete.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        client.DefaultRequestHeaders.Authorization = null;
        var loginAfterDelete = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        loginAfterDelete.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var remainingWithEmail = db.Users.SingleOrDefault(u => u.Email == email);
        remainingWithEmail.Should().BeNull();
    }

    [Fact]
    public async Task AuthAndProfileEndpoints_ExposeUserIdAndRolesAcrossRegisterLoginRefreshChangePasswordAndProfile()
    {
        using var client = CreateClient();
        var initialEmail = $"mobile-identity-{Guid.NewGuid():N}@rideshare.ee";
        var updatedEmail = $"mobile-identity-updated-{Guid.NewGuid():N}@rideshare.ee";

        // 1. Register -> returns non-empty Guid UserId and empty Roles
        var registerResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = initialEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mari",
            LastName = "Tamm",
            DeviceName = "iPhone 16 Pro"
        });
        registerResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var registerJwt = (await registerResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        registerJwt.UserId.Should().NotBe(Guid.Empty);
        registerJwt.Roles.Should().BeEmpty();
        var userId = registerJwt.UserId;

        // Assign Admin role to verify Roles are surfaced consistently on every auth/profile response
        using (var scope = _factory.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
            if (!await roleManager.RoleExistsAsync("Admin"))
            {
                await roleManager.CreateAsync(new Role { Name = "Admin", DisplayName = "Admin" });
            }

            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var user = await userManager.FindByIdAsync(userId.ToString());
            user.Should().NotBeNull();
            (await userManager.AddToRoleAsync(user!, "Admin")).Succeeded.Should().BeTrue();
        }

        // 2. Login -> returns UserId and Admin role
        var loginResp = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = initialEmail,
            Password = "Password1!",
            DeviceName = "iPhone 16 Pro"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var loginJwt = (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        loginJwt.UserId.Should().Be(userId);
        loginJwt.Roles.Should().BeEquivalentTo(["Admin"]);

        // 3. Refresh -> returns UserId and Admin role
        var refreshResp = await client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = loginJwt.RefreshToken
        });
        refreshResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var refreshJwt = (await refreshResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        refreshJwt.UserId.Should().Be(userId);
        refreshJwt.Roles.Should().BeEquivalentTo(["Admin"]);

        // 4. GetProfile -> returns Id and Admin role
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshJwt.Token);
        var getProfileResp = await client.GetAsync("api/v1/Account/Profile");
        getProfileResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fetchedProfile = (await getProfileResp.Content.ReadFromJsonAsync<UserProfile>())!;
        fetchedProfile.Id.Should().Be(userId);
        fetchedProfile.Roles.Should().BeEquivalentTo(["Admin"]);

        // 5. UpdateProfile (without email change) -> returns Id and Admin role
        var sameEmailUpdateResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari-Liis",
            LastName = "Tamm",
            Email = initialEmail
        });
        sameEmailUpdateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sameEmailProfile = (await sameEmailUpdateResp.Content.ReadFromJsonAsync<UserProfile>())!;
        sameEmailProfile.Id.Should().Be(userId);
        sameEmailProfile.Roles.Should().BeEquivalentTo(["Admin"]);
        sameEmailProfile.JwtResponse.Should().BeNull();

        // 6. UpdateProfile (with email change) -> returns Id, Roles, and refreshed JwtResponse with UserId & Roles
        var emailUpdateResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari-Liis",
            LastName = "Tamm",
            Email = updatedEmail,
            CurrentPassword = "Password1!"
        });
        emailUpdateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var emailUpdatedProfile = (await emailUpdateResp.Content.ReadFromJsonAsync<UserProfile>())!;
        emailUpdatedProfile.Id.Should().Be(userId);
        emailUpdatedProfile.Roles.Should().BeEquivalentTo(["Admin"]);
        emailUpdatedProfile.JwtResponse.Should().NotBeNull();
        emailUpdatedProfile.JwtResponse!.UserId.Should().Be(userId);
        emailUpdatedProfile.JwtResponse.Roles.Should().BeEquivalentTo(["Admin"]);

        // 7. ChangePassword -> returns UserId and Admin role
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", emailUpdatedProfile.JwtResponse.Token);
        var changePasswordResp = await client.PostAsJsonAsync("api/v1/Account/ChangePassword", new ChangePasswordRequest
        {
            CurrentPassword = "Password1!",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        });
        changePasswordResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var changedJwt = (await changePasswordResp.Content.ReadFromJsonAsync<JwtResponse>())!;
        changedJwt.UserId.Should().Be(userId);
        changedJwt.Roles.Should().BeEquivalentTo(["Admin"]);
    }

    [Fact]
    public async Task UpdateProfile_EmailRotation_PreservesSessionDeviceNameOrUsesExplicitDeviceName()
    {
        using var client = CreateClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Dart/3.5 (dart:io)");
        var email1 = $"device-preserve-{Guid.NewGuid():N}@rideshare.ee";
        var email2 = $"device-preserve-2-{Guid.NewGuid():N}@rideshare.ee";
        var email3 = $"device-preserve-3-{Guid.NewGuid():N}@rideshare.ee";

        var regResp = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email1,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mobile",
            LastName = "User",
            DeviceName = "iPhone 16 Pro"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var initialJwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        // 1. Omitting DeviceName on email update preserves the current session's deviceName rather than User-Agent
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", initialJwt.Token);
        var updateWithoutDeviceResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mobile",
            LastName = "User",
            Email = email2,
            CurrentPassword = "Password1!"
        });
        updateWithoutDeviceResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var profileAfterFirstUpdate = (await updateWithoutDeviceResp.Content.ReadFromJsonAsync<UserProfile>())!;
        profileAfterFirstUpdate.JwtResponse.Should().NotBeNull();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", profileAfterFirstUpdate.JwtResponse!.Token);
        var sessionsAfterFirstUpdate = (await (await client.GetAsync("api/v1/Account/Sessions"))
            .Content.ReadFromJsonAsync<PagedResult<SessionModel>>())!;
        sessionsAfterFirstUpdate.Items.Should().ContainSingle(s => s.DeviceName == "iPhone 16 Pro" && s.IsCurrent);

        // 2. Supplying explicit DeviceName on email update sets the replacement session's deviceName
        var updateWithDeviceResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mobile",
            LastName = "User",
            Email = email3,
            CurrentPassword = "Password1!",
            DeviceName = "iPhone 16 Pro (Work)"
        });
        updateWithDeviceResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var profileAfterSecondUpdate = (await updateWithDeviceResp.Content.ReadFromJsonAsync<UserProfile>())!;
        profileAfterSecondUpdate.JwtResponse.Should().NotBeNull();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", profileAfterSecondUpdate.JwtResponse!.Token);
        var sessionsAfterSecondUpdate = (await (await client.GetAsync("api/v1/Account/Sessions"))
            .Content.ReadFromJsonAsync<PagedResult<SessionModel>>())!;
        sessionsAfterSecondUpdate.Items.Should().ContainSingle(s => s.DeviceName == "iPhone 16 Pro (Work)" && s.IsCurrent);

        // 3. DeviceName > 256 characters fails validation with 400 BadRequest
        var overlongDeviceResp = await client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mobile",
            LastName = "User",
            Email = email3,
            DeviceName = new string('x', 257)
        });
        overlongDeviceResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task UpdateProfile_EmailChange_RejectsMissingOrIncorrectCurrentPassword_WithoutMutatingEmailOrRevokingSessions()
    {
        var initialEmail = $"email-sec-{Guid.NewGuid():N}@rideshare.ee";
        var attackerEmail = $"attacker-{Guid.NewGuid():N}@rideshare.ee";
        var legitimateNewEmail = $"email-sec-new-{Guid.NewGuid():N}@rideshare.ee";

        using var session1Client = CreateClient();
        var regResp = await session1Client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = initialEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mari",
            LastName = "Tamm",
            PhoneNumber = "+372 5000 0001"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session1Jwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        using var session2Client = CreateClient();
        var loginResp = await session2Client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = initialEmail,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session2Jwt = (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        session1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session1Jwt.Token);
        session2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session2Jwt.Token);

        // 1. Missing CurrentPassword on email change -> 400 BadRequest
        var missingPwdResp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Attacker",
            LastName = "Name",
            Email = attackerEmail
        });
        missingPwdResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var missingPwdBody = await missingPwdResp.Content.ReadAsStringAsync();
        missingPwdBody.Should().NotContain("jwtResponse");
        missingPwdBody.Should().Contain(ApiErrorCodes.ValidationFailed);

        // 2. Whitespace CurrentPassword on email change -> 400 BadRequest
        var blankPwdResp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Attacker",
            LastName = "Name",
            Email = attackerEmail,
            CurrentPassword = "   "
        });
        blankPwdResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Incorrect CurrentPassword on email change -> 400 BadRequest with invalid_credentials
        var wrongPwdResp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Attacker",
            LastName = "Name",
            Email = attackerEmail,
            CurrentPassword = "WrongPassword1!"
        });
        wrongPwdResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var wrongPwdBody = await wrongPwdResp.Content.ReadAsStringAsync();
        wrongPwdBody.Should().NotContain("jwtResponse");
        wrongPwdBody.Should().Contain(ApiErrorCodes.InvalidCredentials);

        // 4. Email was NOT mutated and neither session was revoked
        var profile1 = await (await session1Client.GetAsync("api/v1/Account/Profile"))
            .Content.ReadFromJsonAsync<UserProfile>();
        profile1.Should().NotBeNull();
        profile1!.Email.Should().Be(initialEmail);
        profile1.FirstName.Should().Be("Mari");

        var profile2Resp = await session2Client.GetAsync("api/v1/Account/Profile");
        profile2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile2 = await profile2Resp.Content.ReadFromJsonAsync<UserProfile>();
        profile2!.Email.Should().Be(initialEmail);

        // Session 2 refresh token is still valid (not revoked)
        session2Client.DefaultRequestHeaders.Authorization = null;
        var session2RefreshResp = await session2Client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session2Jwt.RefreshToken
        });
        session2RefreshResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Non-email update WITHOUT CurrentPassword still succeeds
        var nonEmailResp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari-Liis",
            LastName = "Tamm",
            Email = initialEmail,
            PhoneNumber = "+372 5000 0099",
            Bio = "Friendly commuter"
        });
        nonEmailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var nonEmailProfile = (await nonEmailResp.Content.ReadFromJsonAsync<UserProfile>())!;
        nonEmailProfile.FirstName.Should().Be("Mari-Liis");
        nonEmailProfile.Bio.Should().Be("Friendly commuter");
        nonEmailProfile.JwtResponse.Should().BeNull();

        // 6. Email change WITH correct CurrentPassword succeeds and issues refreshed JWT
        var validEmailChangeResp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari-Liis",
            LastName = "Tamm",
            Email = legitimateNewEmail,
            CurrentPassword = "Password1!"
        });
        validEmailChangeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var changedProfile = (await validEmailChangeResp.Content.ReadFromJsonAsync<UserProfile>())!;
        changedProfile.Email.Should().Be(legitimateNewEmail);
        changedProfile.JwtResponse.Should().NotBeNull();
    }

    [Fact]
    public async Task UpdateProfile_EmailChange_RepeatedInvalidCurrentPassword_LocksAccountPersistsLockoutAndRevokesSessionsAndDevices()
    {
        var initialEmail = $"email-lockout-{Guid.NewGuid():N}@rideshare.ee";
        var attackerEmail = $"attacker-lockout-{Guid.NewGuid():N}@rideshare.ee";
        var pushToken = $"fcm-lockout-token-{Guid.NewGuid():N}-padding-for-length";

        using var session1Client = CreateClient();
        var regResp = await session1Client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = initialEmail,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mari",
            LastName = "Tamm",
            PhoneNumber = "+372 5000 0001"
        });
        regResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session1Jwt = (await regResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        using var session2Client = CreateClient();
        var loginResp = await session2Client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = initialEmail,
            Password = "Password1!"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var session2Jwt = (await loginResp.Content.ReadFromJsonAsync<JwtResponse>())!;

        session1Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session1Jwt.Token);
        session2Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session2Jwt.Token);

        // Register a push device so we verify device revocation on lockout
        var registerDeviceResp = await session1Client.PostAsJsonAsync("api/v1/Devices", new RegisterDeviceRequest
        {
            Platform = "Android",
            PushToken = pushToken,
            DeviceName = "Pixel 9"
        });
        registerDeviceResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // First 4 invalid CurrentPassword attempts on email change return 400 BadRequest (invalid_credentials)
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var resp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
            {
                FirstName = "Mari",
                LastName = "Tamm",
                Email = attackerEmail,
                CurrentPassword = $"WrongPassword{attempt}!"
            });
            resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var body = await resp.Content.ReadAsStringAsync();
            body.Should().Contain(ApiErrorCodes.InvalidCredentials);
        }

        // 5th invalid CurrentPassword attempt triggers Identity lockout -> 423 Locked (account_locked)
        var lockoutResp = await session1Client.PutAsJsonAsync("api/v1/Account/Profile", new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = attackerEmail,
            CurrentPassword = "WrongPassword5!"
        });
        lockoutResp.StatusCode.Should().Be(HttpStatusCode.Locked);
        var lockoutBody = await lockoutResp.Content.ReadAsStringAsync();
        lockoutBody.Should().Contain(ApiErrorCodes.AccountLocked);
        lockoutBody.Should().NotContain("jwtResponse");

        // Verify lockout state, original email, revoked refresh tokens, and soft-deleted push devices persisted in DB
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = db.Users.Single(u => u.Id == session1Jwt.UserId);
            user.Email.Should().Be(initialEmail);
            user.LockoutEnd.Should().NotBeNull();
            user.LockoutEnd!.Value.Should().BeAfter(DateTimeOffset.UtcNow);

            var activeTokens = db.RefreshTokens
                .Where(t => t.UserId == session1Jwt.UserId && t.RevokedAt == null)
                .ToList();
            activeTokens.Should().BeEmpty();

            var activeDevices = db.UserDevices
                .Where(d => d.UserId == session1Jwt.UserId && !d.IsDeleted)
                .ToList();
            activeDevices.Should().BeEmpty();
        }

        // Existing access tokens and refresh tokens for both sessions are rejected (401 Unauthorized)
        (await session1Client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await session2Client.GetAsync("api/v1/Account/Profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        session2Client.DefaultRequestHeaders.Authorization = null;
        var refreshAfterLockout = await session2Client.PostAsJsonAsync("api/v1/Account/Refresh", new RefreshTokenRequest
        {
            RefreshToken = session2Jwt.RefreshToken
        });
        refreshAfterLockout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Subsequent login with the correct password is also blocked with 423 Locked
        session1Client.DefaultRequestHeaders.Authorization = null;
        var loginAfterLockout = await session1Client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = initialEmail,
            Password = "Password1!"
        });
        loginAfterLockout.StatusCode.Should().Be(HttpStatusCode.Locked);
    }
}