using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using WallsShop.DTO;
using WallsShop.Services;

namespace WallsShop.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CartController : ControllerBase
{
    private readonly CartService _cartService;

    public CartController(CartService cartService) => _cartService = cartService;

    private string? GetUserId() => User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    private static CartResponseDto BuildCartResponse(List<CartItem> items)
    {
        var summary = new OrderSummaryDto
        {
            TotalOriginalPrice = items.Sum(i => i.OriginalPrice * i.Quantity),
            TotalPrice = items.Sum(i => i.UnitPrice * i.Quantity),
            TotalProductsCount = items.Sum(i => i.Quantity),
            Count = items.Count
        };
        summary.TotalDiscount = summary.TotalPrice - summary.TotalOriginalPrice;

        return new CartResponseDto
        {
            Items = items,
            Summary = summary
        };
    }

    private async Task<List<CartItem>> ResolveCartItemsAsync(GetCartDto? getCartDto, string languageCode)
    {
        var authenticatedUserId = GetUserId();
        if (!string.IsNullOrEmpty(authenticatedUserId))
            return await _cartService.GetCartItems(authenticatedUserId, languageCode);

        if (getCartDto?.ShoppingCart?.Items != null && getCartDto.ShoppingCart.Items.Any())
            return await _cartService.GetProductImageName(getCartDto.ShoppingCart.Items, languageCode);

        return new List<CartItem>();
    }

    /// <summary>Adds an item to the authenticated user's cart.</summary>
    /// <param name="itemDto">The cart item (product, variant, color and quantity) to add.</param>
    /// <returns>A success message confirming the item was added.</returns>
    [Authorize]
    [HttpPost("add-item")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> AddToCart([FromBody] CartItem itemDto)
    {
        if (itemDto.Quantity <= 0)
            return BadRequest(new { Message = "Quantity must be greater than 0" });

        var userId = GetUserId();
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        await _cartService.AddToCart(userId, itemDto);

        return Ok(new { Message = "Item added to cart successfully" });
    }

    /// <summary>Retrieves the cart items with their price summary, for either the authenticated user or an anonymous cart.</summary>
    /// <param name="getCartDto">The anonymous shopping cart payload used when the user is not authenticated.</param>
    /// <param name="languageCode">The language code used for localized product data; defaults to "ar".</param>
    /// <returns>The cart items and their order summary.</returns>
    [HttpPost("get-cart")]
    [ProducesResponseType(typeof(CartResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCartItems([FromBody] GetCartDto getCartDto, [FromQuery] string languageCode = "ar")
    {
        var finalItems = await ResolveCartItemsAsync(getCartDto, languageCode);
        return Ok(BuildCartResponse(finalItems));
    }

    /// <summary>Gets the number of items in the cart for the authenticated user or an anonymous cart.</summary>
    /// <param name="getCartDto">The anonymous shopping cart payload used when the user is not authenticated.</param>
    /// <param name="languageCode">The language code used for localized product data; defaults to "ar".</param>
    /// <returns>The total count of items in the cart.</returns>
    [HttpPost("get-Count-Of-cart")]
    [ProducesResponseType(typeof(int), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCartItemsCount([FromBody] GetCartDto getCartDto, [FromQuery] string languageCode = "ar")
    {
        var authenticatedUserId = GetUserId();

        int count = 0;

        if (string.IsNullOrEmpty(authenticatedUserId))
        {
            if (getCartDto?.ShoppingCart?.Items != null && getCartDto.ShoppingCart.Items.Any())
            {
                count = await _cartService.GetProductImageNameCount(getCartDto.ShoppingCart.Items, languageCode);
            }
        }
        else
        {
            count = await _cartService.GetCartItemsCount(authenticatedUserId, languageCode);
        }

        return Ok(count);
    }

    /// <summary>Updates the quantity of a specific item in the authenticated user's cart.</summary>
    /// <param name="request">Identifies the cart line (product, variant, color) and its new quantity.</param>
    /// <param name="languageCode">The language code used for localized product data; defaults to "ar".</param>
    /// <returns>The updated cart items and order summary, or the request result.</returns>
    [HttpPost("update-quantity")]
    [ProducesResponseType(typeof(CartResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateQuantity([FromBody] UpdateQuantityRequestDto request, [FromQuery] string languageCode = "ar")
    {
        var userId = GetUserId();
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var updatedItems = await _cartService.UpdateQuantityAsync(
            userId,
            request.ProductId,
            request.VarianceId,
            request.Quantity,
            request.ColorId,
            languageCode
        );

        if (updatedItems == null)
        {
            return NotFound(new { Message = "Product not found in cart" });
        }

        return Ok(BuildCartResponse(updatedItems));
    }

    /// <summary>Recomputes and returns the cart items and order summary for the authenticated user or an anonymous cart.</summary>
    /// <param name="getCartDto">The anonymous shopping cart payload used when the user is not authenticated.</param>
    /// <param name="languageCode">The language code used for localized product data; defaults to "ar".</param>
    /// <returns>The refreshed cart items and their order summary.</returns>
    [HttpPost("Update-cart-items")]
    [ProducesResponseType(typeof(CartResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateCartItems([FromBody] GetCartDto getCartDto, [FromQuery] string languageCode = "ar")
    {
        var finalItems = await ResolveCartItemsAsync(getCartDto, languageCode);
        return Ok(BuildCartResponse(finalItems));
    }

    /// <summary>Removes a specific item from the authenticated user's cart.</summary>
    /// <param name="request">Identifies the cart line (product, variant, color) to remove.</param>
    /// <param name="languageCode">The language code used for localized product data; defaults to "ar".</param>
    /// <returns>The remaining cart items and order summary, or the request result.</returns>
    [HttpDelete("delete-item")]
    [ProducesResponseType(typeof(CartResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteItem([FromBody] UpdateQuantityRequestDto request, [FromQuery] string languageCode = "ar")
    {
        var userId = GetUserId();
        if (string.IsNullOrEmpty(userId)) return Unauthorized();

        var updatedItems = await _cartService.RemoveItemAsync(
            userId,
            request.ProductId,
            request.VarianceId,
            request.ColorId,
            languageCode
        );

        if (updatedItems == null)
        {
            return NotFound(new { Message = "Item not found in cart" });
        }

        return Ok(BuildCartResponse(updatedItems));
    }

    /// <summary>Gets the number of items in the cart of the current (possibly anonymous) user.</summary>
    /// <returns>An object containing the item count.</returns>
    [HttpGet("CountOfItemsInCartForUser")]
    [ProducesResponseType(typeof(CountResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> CountOfItemsInCartForUser()
    {
        var authenticatedUserId = GetUserId();

        if (string.IsNullOrEmpty(authenticatedUserId))
            return Ok(new { Count = 0 });

        int count = await _cartService.GetCartItemsCount(authenticatedUserId, "ar");

        return Ok(new { Count = count });
    }
}