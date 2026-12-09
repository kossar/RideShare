using Asp.Versioning;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.Application.DTOs.Faq;
using RideShare.Application.Services;

namespace RideShare.API.Controllers;

/// <summary>
/// Frequently Asked Questions (KKK) controller.
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
public class FaqController : ControllerBase
{
    private readonly IFaqService _faqService;

    /// <summary>
    /// Initializes a new instance of <see cref="FaqController"/>.
    /// </summary>
    public FaqController(IFaqService faqService)
    {
        _faqService = faqService;
    }

    /// <summary>
    /// Lists active FAQ entries, optionally filtered by keyword.
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(IReadOnlyList<FaqItemModel>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FaqItemModel>>> GetFaqs(
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        var items = await _faqService.GetAllAsync(search, cancellationToken);
        return Ok(items);
    }

    /// <summary>
    /// Creates a new FAQ entry (Admin only).
    /// </summary>
    [HttpPost]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(FaqItemModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<FaqItemModel>> CreateFaq(
        [FromBody] CreateUpdateFaqRequest request,
        CancellationToken cancellationToken = default)
    {
        var created = await _faqService.CreateAsync(request, User.GetUserId()!.Value, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>
    /// Updates an existing FAQ entry (Admin only).
    /// </summary>
    [HttpPut("{id:guid}")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(FaqItemModel), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FaqItemModel>> UpdateFaq(
        Guid id,
        [FromBody] CreateUpdateFaqRequest request,
        CancellationToken cancellationToken = default)
    {
        var updated = await _faqService.UpdateAsync(id, request, cancellationToken);
        if (updated == null)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "FAQ entry not found.");
        }

        return Ok(updated);
    }

    /// <summary>
    /// Soft-deletes an FAQ entry (Admin only).
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme, Roles = "Admin")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteFaq(Guid id, CancellationToken cancellationToken = default)
    {
        var deleted = await _faqService.DeleteAsync(id, cancellationToken);
        if (!deleted)
        {
            return this.ProblemResponse(StatusCodes.Status404NotFound, "FAQ entry not found.");
        }

        return NoContent();
    }
}