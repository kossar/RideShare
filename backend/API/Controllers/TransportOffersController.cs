using API.DTO.v1.Mappers;
using API.DTO.v1.Models;
using API.DTO.v1.Models.TransportOffer;
using Asp.Versioning;
using AutoMapper;
using Contracts.BLL.App;
using Extensions.Base;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace API.Controllers;

/// <summary>
/// TransportOffers controller
/// </summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
[ApiController]
[Authorize(AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class TransportOffersController : ControllerBase
{
    private readonly IAppBLL _bll;
    private readonly API.DTO.v1.Mappers.TransportOfferMapper _transportOfferMapper;

    /// <summary>
    /// TransportOffers controller constructor
    /// </summary>
    /// <param name="bll">IAppBLL</param>
    /// <param name="mapper">Mapper to map TransportOffer entity between BLL and PublicApi layers</param>
    public TransportOffersController(IAppBLL bll, IMapper mapper)
    {
        _bll = bll;
        _transportOfferMapper = new TransportOfferMapper(mapper);
    }

    // GET: api/TransportOffers
    /// <summary>
    /// Get all public TransportOffer ads
    /// </summary>
    /// <returns>List of API.DTO.v1.Models.Ad.TransportAdListModel</returns>
    [HttpGet]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(IEnumerable<API.DTO.v1.Models.Ad.TransportAdListModel>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<API.DTO.v1.Models.Ad.TransportAdListModel>>> GetTransportOffers()
    {
        var viewerUserId = User.GetUserId();
        var res = (await _bll.TransportOffers.GetAllWithIncludingsAsync())
            .Select(t => _transportOfferMapper.MapTransportOfferToListItem(t, viewerUserId));
        return Ok(res);
    }

    // GET: api/TransportOffers/mine
    /// <summary>
    /// Get all TransportOffers owned by the authenticated user
    /// </summary>
    /// <returns>List of API.DTO.v1.Models.Ad.TransportAdListModel</returns>
    [HttpGet("mine")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(IEnumerable<API.DTO.v1.Models.Ad.TransportAdListModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IEnumerable<API.DTO.v1.Models.Ad.TransportAdListModel>>> GetMyTransportOffers()
    {
        var userId = User.GetUserId()!.Value;
        var res = (await _bll.TransportOffers.GetAllWithIncludingsAsync(userId))
            .Select(t => _transportOfferMapper.MapTransportOfferToListItem(t, userId));
        return Ok(res);
    }

    // GET: api/TransportOffers/5
    /// <summary>
    /// Get TransportOffer by Id
    /// </summary>
    /// <param name="id">GUID</param>
    /// <returns>TransportOfferModel</returns>
    [HttpGet("{id}")]
    [AllowAnonymous]
    [Produces("application/json")]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(TransportOfferModel), StatusCodes.Status200OK)]
    public async Task<ActionResult<TransportOfferModel>> GetTransportOffer(Guid id)
    {

        var transportOffer = await _bll.TransportOffers.FirstOrDefaultAsync(id);

        if (transportOffer == null)
        {
            return NotFound(new Message("Cannot find this id: " + id));
        }

        return _transportOfferMapper.Map(transportOffer)!;
    }

    // PUT: api/TransportOffers/5
    // To protect from overposting attacks, see https://go.microsoft.com/fwlink/?linkid=2123754
    // Update TransportOffer
    //[HttpPut("{id}")]
    //[Consumes("application/json")]
    //[Produces("application/json")]
    //[ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
    //[ProducesResponseType(typeof(Message), StatusCodes.Status400BadRequest)]
    //[ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    //public async Task<IActionResult> PutTransportOffer(Guid id, TransportOfferDto transportOffer)
    //{
    //    if (id != transportOffer.Id)
    //    {
    //        return BadRequest(new Message("Cannot update. Id: " + id + " not found."));
    //    }

    //    var bllTransportOffer = _transportOfferMapper.Map(transportOffer);
    //    if (bllTransportOffer!.Trailer != null)
    //    {
    //        bllTransportOffer.Trailer.AppUserId = User.GetUserId()!.Value;
    //    }

    //    bllTransportOffer.Vehicle!.AppUserId = User.GetUserId()!.Value;
    //    _bll.TransportOffers.Update(bllTransportOffer!);
    //    await _bll.SaveChangesAsync();

    //    return NoContent();
    //}

    // POST: api/TransportOffers
    // To protect from overposting attacks, see https://go.microsoft.com/fwlink/?linkid=2123754
    /// <summary>
    /// Save new TransportOffer
    /// </summary>
    /// <param name="transportOffer">API.DTO.v1.Models.TransportOffer.TransportOfferDtoAdd</param>
    /// <returns>API.DTO.v1.Models.TransportOffer.TransportOfferDto</returns>
    [HttpPost]
    [Consumes("application/json")]
    [Produces("application/json")]
    [ProducesResponseType(typeof(TransportOfferModel), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<TransportOfferModel>> PostTransportOffer(API.DTO.v1.Models.TransportOffer.CreateUpdateTransportOfferModel transportOffer)
    {
        var bllTransportOffer = _transportOfferMapper.MapToBll(transportOffer, User.GetUserId()!.Value);
        var addedTransportOffer = _bll.TransportOffers.Add(bllTransportOffer);
        await _bll.SaveChangesAsync();

        var returnTransportOffer = _transportOfferMapper.Map(addedTransportOffer);
        return CreatedAtAction("GetTransportOffer", new { id = returnTransportOffer!.Id }, returnTransportOffer);
    }

    // DELETE: api/TransportOffers/5
    /// <summary>
    /// Delete TransportOffer
    /// </summary>
    /// <param name="id">GUID</param>
    /// <returns>NoContent</returns>
    [HttpDelete("{id}")]
    [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(Message), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(void), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> DeleteTransportOffer(Guid id)
    {
        var userId = User.GetUserId()!.Value;
        var transportOffer = await _bll.TransportOffers.FirstOrDefaultAsync(id, userId);
        if (transportOffer == null)
        {
            return NotFound(new Message("Cant delete. Cannot find id: " + id));
        }

        _bll.TransportOffers.Remove(transportOffer, userId);
        await _bll.SaveChangesAsync();

        return NoContent();
    }

    private async Task<bool> TransportOfferExists(Guid id)
    {
        return await _bll.TransportOffers.ExistsAsync(id);
    }
}