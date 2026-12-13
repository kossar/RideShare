using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.Services;

namespace RideShare.API.Controllers.Identity;

/// <summary>
/// Controller for managing user-to-user blocks on behalf of the authenticated account.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/Account/[action]")]
[Tags("Account")]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class AccountBlocksController : ControllerBase
{
    private readonly IUserBlockService _userBlockService;

    /// <summary>
    /// Initializes a new instance of <see cref="AccountBlocksController"/>.
    /// </summary>
    public AccountBlocksController(IUserBlockService userBlockService)
    {
        _userBlockService = userBlockService;
    }

    /// <summary>
    /// Gets a paginated list of users blocked by the authenticated user.
    /// </summary>
    [HttpGet]
    [ActionName("Blocks")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(PagedResult<BlockedUserModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<BlockedUserModel>>> GetBlocks(
        [FromQuery] PagedQueryParams query,
        CancellationToken cancellationToken = default)
    {
        var blocks = await _userBlockService.GetBlocksAsync(
            User.GetUserId()!.Value,
            query.Page,
            query.PageSize,
            cancellationToken);
        return Ok(blocks);
    }

    /// <summary>
    /// Blocks another user so they cannot send ride offers, seat requests, or chat messages to the caller.
    /// </summary>
    [HttpPost]
    [ActionName("Blocks")]
    [Idempotent]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(BlockedUserModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BlockedUserModel>> BlockUser(
        [FromBody] CreateUserBlockRequest dto,
        CancellationToken cancellationToken = default)
    {
        var result = await _userBlockService.BlockUserAsync(User.GetUserId()!.Value, dto, cancellationToken);
        return this.ToCreatedActionResult(result);
    }

    /// <summary>
    /// Unblocks a previously blocked user.
    /// </summary>
    [HttpDelete("{blockedUserId:guid}")]
    [ActionName("Blocks")]
    [Produces("application/json")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnblockUser(
        Guid blockedUserId,
        CancellationToken cancellationToken = default)
    {
        var result = await _userBlockService.UnblockUserAsync(User.GetUserId()!.Value, blockedUserId, cancellationToken);
        return this.ToNoContentActionResult(result);
    }
}