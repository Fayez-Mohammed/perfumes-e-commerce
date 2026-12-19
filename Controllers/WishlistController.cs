using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using WallsShop.DTO;
using WallsShop.Repository;

namespace WallsShop.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class WishlistController(WishlistRepository repo) : ControllerBase
{
    private string? GetUserId() => User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    /// <summary>Adds a product to the authenticated user's wishlist.</summary>
    /// <param name="wishlistDto">The wishlist item to add.</param>
    /// <returns>A success message confirming the item was added.</returns>
    [HttpPost("add")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Add([FromBody] WhishlistDto wishlistDto)
    {
        var userId = GetUserId();
        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        await repo.AddToWishlist(wishlistDto, userId);
        return Ok(new { Message = "Item added to wishlist successfully" });
    }

    /// <summary>Gets the wishlist of the authenticated user, or the details of the supplied wishlist items for anonymous users.</summary>
    /// <param name="wishlistDto">The wishlist items to resolve when the user is not authenticated.</param>
    /// <param name="LanguageCode">The language code used for localized product data; defaults to "en".</param>
    /// <returns>A list of product overviews representing the user's wishlist when authenticated (under 'response'), otherwise the resolved products (under 'products').</returns>
    [AllowAnonymous]
    [HttpGet("get")]
    [ProducesResponseType(typeof(List<ProductOverviewDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get([FromQuery] WhishlistDto wishlistDto, [FromQuery] string LanguageCode = "en")
    {
        var userId = GetUserId();

        if (User.Identity?.IsAuthenticated == true && !string.IsNullOrEmpty(userId))
        {
            var response = await repo.GetWishlist(userId, LanguageCode);
            return Ok(new { response });
        }

        var products = await repo.GetProducts(wishlistDto, LanguageCode);
        return Ok(new { products });
    }

    /// <summary>Gets the wishlist item count for an anonymous user from the supplied product identifiers.</summary>
    /// <param name="ProductIds">The product identifiers to count in the wishlist.</param>
    /// <returns>The wishlist count for the supplied products under the 'products' property.</returns>
    [AllowAnonymous]
    [HttpGet("CountWishlistItemsForNotAuthenticated")]
    [ProducesResponseType(typeof(CountResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> WithListCount([FromQuery] List<int> ProductIds)
    {
        var products = await repo.GetWishlistCount(ProductIds);
        return Ok(new { products });
    }

    /// <summary>Gets the number of wishlist items belonging to the authenticated user.</summary>
    /// <returns>An object containing the wishlist count, or the request result when the user is not authenticated.</returns>
    [HttpGet("CountOfWishlistsByUserId")]
    [ProducesResponseType(typeof(CountResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> CountOfWithlists()
    {
        var userId = GetUserId();
        if (string.IsNullOrEmpty(userId))
        {
            return BadRequest(new { Message = "User not authenticated" });
        }

        var count = await repo.CountOFWishlistForSpecificUser(userId);
        return Ok(new { Count = count });
    }

    /// <summary>Removes a product from the authenticated user's wishlist.</summary>
    /// <param name="productId">The identifier of the product to remove.</param>
    /// <returns>A success message confirming the item was removed.</returns>
    [HttpDelete("remove")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Remove([FromQuery] int productId)
    {
        var userId = GetUserId();
        if (string.IsNullOrEmpty(userId))
            return Unauthorized();

        await repo.RemoveFromWishlist(userId, productId);
        return Ok(new { Message = "Item removed from wishlist successfully" });
    }
}