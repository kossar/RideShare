using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for public user trust profiles.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class UsersController : ControllerBase
{
    private readonly IUserProfileService _userProfileService;

    /// <summary>
    /// Initializes a new instance of <see cref="UsersController"/>.
    /// </summary>
    public UsersController(IUserProfileService userProfileService)
    {
        _userProfileService = userProfileService;
    }

    /// <summary>
    /// Gets a non-PII public trust profile and paginated reviews for an active user.
    /// </summary>
    [HttpGet("{id:guid}/public-profile")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PublicUserProfileModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicUserProfileModel>> GetPublicProfile(
        Guid id,
        [FromQuery] int page = PaginationParams.DefaultPage,
        [FromQuery] int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var result = await _userProfileService.GetPublicProfileAsync(id, page, pageSize, cancellationToken);
        return result.Outcome == ServiceOutcome.Success
            ? Ok(result.Data)
            : this.ToProblemActionResult(result);
    }
}