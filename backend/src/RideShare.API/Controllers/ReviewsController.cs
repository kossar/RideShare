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
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(ReviewModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewModel>> CreateReview(
        [FromBody] CreateReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await _reviewService.CreateAsync(request, User.GetUserId()!.Value, cancellationToken);
        return result.Outcome switch
        {
            TransportOutcome.Success => StatusCode(StatusCodes.Status201Created, result.Data),
            TransportOutcome.BadRequest => BadRequest(new Message(result.ErrorMessage ?? "Bad request.")),
            TransportOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new Message(result.ErrorMessage ?? "Forbidden.")),
            TransportOutcome.NotFound => NotFound(new Message(result.ErrorMessage ?? "Not found.")),
            TransportOutcome.Conflict => Conflict(new Message(result.ErrorMessage ?? "Conflict.")),
            _ => StatusCode(StatusCodes.Status500InternalServerError, new Message("Unexpected error."))
        };
    }

    /// <summary>
    /// Gets a user's average rating, review count, and recent reviews.
    /// </summary>
    [HttpGet("user/{userId:guid}")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(UserRatingSummaryModel), StatusCodes.Status200OK)]
    public async Task<ActionResult<UserRatingSummaryModel>> GetForUser(
        Guid userId,
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var summary = await _reviewService.GetForUserAsync(userId, limit, cancellationToken);
        return Ok(summary);
    }
}