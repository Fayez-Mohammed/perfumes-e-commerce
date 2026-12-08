using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WallsShop.DTO;
using WallsShop.Repository;

namespace WallsShop.Controllers;

[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class OffersController(OfferRepository repo) : ControllerBase
{
    /// <summary>
    /// Gets the current offers localized according to the requested language.
    /// </summary>
    /// <param name="languageCode">The language code that selects the localized offer content.</param>
    /// <returns>An object containing the active offers list (or an empty list if none exist) under the response property.</returns>
    [ProducesResponseType(typeof(List<OfferReturnDto>), StatusCodes.Status200OK)]
    [HttpGet("get-offer")]
    public async Task<IActionResult> GetOffers([FromQuery] string languageCode = "ar")
    {
        var offers = await repo.GetOffers(languageCode);
        return Ok(new { response = offers ?? new List<OfferReturnDto>() });
    }
}
