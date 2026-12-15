using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;
using RideShare.Application.DTOs.Identity;
using RideShare.IntegrationTests.Factories;
using Xunit;

namespace RideShare.IntegrationTests.Tests;

public class SecurityConfigTests : IClassFixture<RideShareWebApplicationFactory>
{
    private readonly RideShareWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public SecurityConfigTests(RideShareWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("test_database_name", Guid.NewGuid().ToString());
            })
            .CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });
    }

    [Fact]
    public async Task Health_Endpoint_ShouldReturnOk()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Cors_AllowedOrigin_ShouldReturnAllowOriginHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "http://localhost:3000");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values));
        Assert.Contains("http://localhost:3000", values);
    }

    [Fact]
    public async Task Cors_DisallowedOrigin_ShouldNotReturnAllowOriginHeader()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "https://evil.example.com");

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("http://localhost:3000")]
    [InlineData("http://localhost:5173")]
    public async Task Cors_DevelopmentEnvironment_WithoutManualOverride_ShouldAllowLocalDevOrigins(string origin)
    {
        await using var devFactory = new EnvironmentCorsFactory("Development");
        using var client = devFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var getRequest = new HttpRequestMessage(HttpMethod.Get, "/health");
        getRequest.Headers.Add("Origin", origin);
        var getResponse = await client.SendAsync(getRequest);

        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        Assert.True(getResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var getOrigins));
        Assert.Contains(origin, getOrigins);

        using var preflightRequest = new HttpRequestMessage(HttpMethod.Options, "/api/v1/Faq");
        preflightRequest.Headers.Add("Origin", origin);
        preflightRequest.Headers.Add("Access-Control-Request-Method", "GET");
        preflightRequest.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        var preflightResponse = await client.SendAsync(preflightRequest);

        Assert.Equal(HttpStatusCode.NoContent, preflightResponse.StatusCode);
        Assert.True(preflightResponse.Headers.TryGetValues("Access-Control-Allow-Origin", out var preflightOrigins));
        Assert.Contains(origin, preflightOrigins);
        Assert.True(preflightResponse.Headers.TryGetValues("Access-Control-Allow-Credentials", out var allowCredentials));
        Assert.Contains("true", allowCredentials);
    }

    [Fact]
    public async Task Cors_DevelopmentEnvironment_WithoutManualOverride_ShouldDisallowUntrustedOrigin()
    {
        await using var devFactory = new EnvironmentCorsFactory("Development");
        using var client = devFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", "https://evil.example.com");
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("http://localhost:3000")]
    [InlineData("http://localhost:5173")]
    public async Task Cors_ProductionEnvironment_WithoutManualOverride_ShouldNotAllowLocalDevOrigins(string origin)
    {
        await using var prodFactory = new EnvironmentCorsFactory("Production");
        using var client = prodFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.Add("Origin", origin);
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void AppSettingsDevelopment_ShouldBeSecretFree_AndConfigureLocalDevOrigins()
    {
        var devSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.Development.json");
        Assert.True(File.Exists(devSettingsPath), $"Expected {devSettingsPath} to exist in test output.");

        using var document = JsonDocument.Parse(File.ReadAllText(devSettingsPath));
        var root = document.RootElement;

        Assert.False(root.TryGetProperty("ConnectionStrings", out _));
        Assert.False(root.TryGetProperty("JWT", out _));
        Assert.False(root.TryGetProperty("Email", out _));

        var allowedOrigins = root
            .GetProperty("Cors")
            .GetProperty("AllowedOrigins")
            .EnumerateArray()
            .Select(element => element.GetString())
            .ToArray();

        Assert.Contains("http://localhost:3000", allowedOrigins);
        Assert.Contains("http://localhost:5173", allowedOrigins);
    }

    [Fact]
    public void Startup_ShortJwtKey_ShouldThrowInvalidOperationException()
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            using var factory = _factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("JWT:Key", "too-short");
            });
            _ = factory.CreateClient();
        });
    }

    [Fact]
    public async Task JwtAuth_WithDistinctConfiguredAudience_AcceptsIssuedTokensAndRejectsIssuerAudience()
    {
        const string jwtKey = "IntegrationTestSigningKey_NotForProductionUse_32Bytes!";
        const string jwtIssuer = "rideshare.ee";
        const string jwtAudience = "rideshare.mobile";

        await using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString("N"));
            builder.UseSetting("JWT:Key", jwtKey);
            builder.UseSetting("JWT:Issuer", jwtIssuer);
            builder.UseSetting("JWT:Audience", jwtAudience);
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var email = $"jwt-audience-{Guid.NewGuid():N}@rideshare.ee";
        var registerResponse = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Mari",
            LastName = "Tamm"
        });
        Assert.Equal(HttpStatusCode.OK, registerResponse.StatusCode);

        var registerJwt = await registerResponse.Content.ReadFromJsonAsync<JwtResponse>();
        Assert.NotNull(registerJwt);
        Assert.False(string.IsNullOrWhiteSpace(registerJwt!.Token));

        var parsedToken = new JwtSecurityTokenHandler().ReadJwtToken(registerJwt.Token);
        Assert.Equal(jwtIssuer, parsedToken.Issuer);
        Assert.Contains(jwtAudience, parsedToken.Audiences);

        using var authedRequest = new HttpRequestMessage(HttpMethod.Get, "api/v1/Account/Profile");
        authedRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", registerJwt.Token);
        var profileResponse = await client.SendAsync(authedRequest);
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);

        var loginResponse = await client.PostAsJsonAsync("api/v1/Account/Login", new Login
        {
            Email = email,
            Password = "Password1!"
        });
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var loginJwt = await loginResponse.Content.ReadFromJsonAsync<JwtResponse>();
        Assert.NotNull(loginJwt);

        using var loginProfileRequest = new HttpRequestMessage(HttpMethod.Get, "api/v1/Account/Profile");
        loginProfileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", loginJwt!.Token);
        var loginProfileResponse = await client.SendAsync(loginProfileRequest);
        Assert.Equal(HttpStatusCode.OK, loginProfileResponse.StatusCode);

        var wrongAudienceToken = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: jwtIssuer,
            audience: jwtIssuer,
            claims: parsedToken.Claims.Where(c =>
                c.Type != JwtRegisteredClaimNames.Aud &&
                c.Type != JwtRegisteredClaimNames.Iss &&
                c.Type != JwtRegisteredClaimNames.Exp &&
                c.Type != JwtRegisteredClaimNames.Nbf &&
                c.Type != JwtRegisteredClaimNames.Iat),
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
                SecurityAlgorithms.HmacSha256)));

        using var wrongAudienceRequest = new HttpRequestMessage(HttpMethod.Get, "api/v1/Account/Profile");
        wrongAudienceRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", wrongAudienceToken);
        var wrongAudienceResponse = await client.SendAsync(wrongAudienceRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongAudienceResponse.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task JwtAuth_WithBlankAudience_FallsBackToIssuer(string blankAudience)
    {
        const string jwtIssuer = "rideshare.ee";

        await using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("test_database_name", Guid.NewGuid().ToString("N"));
            builder.UseSetting("JWT:Issuer", jwtIssuer);
            builder.UseSetting("JWT:Audience", blankAudience);
        });

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var email = $"jwt-blank-aud-{Guid.NewGuid():N}@rideshare.ee";
        var registerResponse = await client.PostAsJsonAsync("api/v1/Account/Register", new Register
        {
            Email = email,
            Password = "Password1!",
            PasswordConfirmation = "Password1!",
            FirstName = "Jaan",
            LastName = "Kask"
        });
        Assert.Equal(HttpStatusCode.OK, registerResponse.StatusCode);

        var jwt = await registerResponse.Content.ReadFromJsonAsync<JwtResponse>();
        Assert.NotNull(jwt);

        var parsedToken = new JwtSecurityTokenHandler().ReadJwtToken(jwt!.Token);
        Assert.Contains(jwtIssuer, parsedToken.Audiences);

        using var profileRequest = new HttpRequestMessage(HttpMethod.Get, "api/v1/Account/Profile");
        profileRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt.Token);
        var profileResponse = await client.SendAsync(profileRequest);
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);
    }

    private sealed class EnvironmentCorsFactory(string environmentName) : RideShareWebApplicationFactory
    {
        protected override bool ConfigureDefaultCors => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseEnvironment(environmentName);
            builder.UseSetting("test_seed_data", "false");
        }
    }
}