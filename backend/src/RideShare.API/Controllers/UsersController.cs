using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Review;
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
    /// Gets a non-PII public trust profile and paginated reviews for an active user (reviewer last names are omitted for anonymous callers).
    /// </summary>
    [HttpGet("{id:guid}/public-profile")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PublicUserProfileModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicUserProfileModel>> GetPublicProfile(
        Guid id,
        [FromQuery] UserReviewsQueryParams query,
        CancellationToken cancellationToken = default)
    {
        var result = await _userProfileService.GetPublicProfileAsync(
            id,
            query.Page,
            query.PageSize,
            User.GetUserId(),
            query.ParseRole(),
            cancellationToken);
        return this.ToActionResult(result);
    }
}