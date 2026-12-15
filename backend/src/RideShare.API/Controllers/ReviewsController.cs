using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Controller for ride participant ratings and reviews.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class ReviewsController : ControllerBase
{
    private readonly IReviewService _reviewService;

    /// <summary>
    /// Initializes a new instance of <see cref="ReviewsController"/>.
    /// </summary>
    public ReviewsController(IReviewService reviewService)
    {
        _reviewService = reviewService;
    }

    /// <summary>
    /// Creates a rating and optional review for a completed/past accepted ride match.
    /// </summary>
    [HttpPost]
    [Idempotent]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ReviewModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewModel>> CreateReview(
        [FromBody] CreateReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _reviewService.CreateAsync(request, User.GetUserId()!.Value, cancellationToken);
        return this.ToCreatedActionResult(result);
    }

    /// <summary>
    /// Gets a user's average rating, role-split rating breakdown, review count, and paginated reviews (reviewer last names are omitted for anonymous callers).
    /// </summary>
    [HttpGet("user/{userId:guid}")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(UserRatingSummaryModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserRatingSummaryModel>> GetForUser(
        Guid userId,
        [FromQuery] UserReviewsQueryParams query,
        CancellationToken cancellationToken = default)
    {
        var result = await _reviewService.GetForUserAsync(
            userId,
            query.Page,
            query.PageSize,
            User.GetUserId(),
            query.ParseRole(),
            cancellationToken);
        return this.ToActionResult(result);
    }
}