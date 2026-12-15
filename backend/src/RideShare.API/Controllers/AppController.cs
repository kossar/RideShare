using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.Application.Common;
using RideShare.Application.DTOs.App;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Public mobile/client bootstrap configuration controller.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
public class AppController : ControllerBase
{
    private readonly IAppConfigService _appConfigService;

    /// <summary>
    /// Initializes a new instance of <see cref="AppController"/>.
    /// </summary>
    public AppController(IAppConfigService appConfigService)
    {
        _appConfigService = appConfigService;
    }

    /// <summary>
    /// Gets public client bootstrap configuration for mobile version gating, store links, maintenance mode, and legal URLs.
    /// </summary>
    [HttpGet("config")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(AppClientConfigModel), StatusCodes.Status200OK)]
    public ActionResult<AppClientConfigModel> GetConfig()
    {
        Response.Headers.CacheControl = $"public, max-age={AppConfigOptions.CacheMaxAgeSeconds}";
        return Ok(_appConfigService.GetClientConfig());
    }
}