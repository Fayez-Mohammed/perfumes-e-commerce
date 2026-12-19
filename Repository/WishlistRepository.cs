using Microsoft.EntityFrameworkCore;
using WallsShop.Context;
using WallsShop.DTO;
using WallsShop.Entity;

namespace WallsShop.Repository;

public class WishlistRepository(WallShopContext ctx)
{
    public async Task<List<ProductOverviewDto>> GetWishlist(string userId, string LanguageCode)
    {
        var ids = await ctx.Wishlists
            .AsNoTracking()
            .Where(w => w.UserId == userId)
            .Select(a => a.ProductId)
            .Distinct()
            .ToListAsync();

        return await GetProductOverviewsAsync(ids, LanguageCode);
    }

    public async Task AddToWishlist(WhishlistDto wishlist, string userId)
    {
        if (string.IsNullOrEmpty(userId) || wishlist?.ProductIds == null || wishlist.ProductIds.Count == 0)
            return;

        var requestedIds = wishlist.ProductIds.Distinct().ToList();

        var validProductIds = await ctx.Products
            .AsNoTracking()
            .Where(p => requestedIds.Contains(p.Id))
            .Select(p => p.Id)
            .ToListAsync();

        if (validProductIds.Count == 0)
            return;

        // Fetch all existing ProductIds for this user in one query
        var existingProductIds = await ctx.Wishlists
            .AsNoTracking()
            .Where(w => w.UserId == userId && validProductIds.Contains(w.ProductId))
            .Select(w => w.ProductId)
            .ToListAsync();

        // Only add new ProductIds
        var newItems = validProductIds
            .Except(existingProductIds)
            .Select(pid => new Wishlist
            {
                UserId = userId,
                ProductId = pid
            })
            .ToList();

        if (newItems.Count == 0)
            return;

        await ctx.Wishlists.AddRangeAsync(newItems);
        await ctx.SaveChangesAsync();
    }

    public async Task<List<ProductOverviewDto>> GetProducts(WhishlistDto? wishlistDto, string LangauageCode)
    {
        if (wishlistDto?.ProductIds == null || wishlistDto.ProductIds.Count == 0)
            return new List<ProductOverviewDto>();

        var ids = wishlistDto.ProductIds.Distinct().ToList();
        return await GetProductOverviewsAsync(ids, LangauageCode);
    }

    public async Task<int> GetWishlistCount(List<int>? wishlistDto)
    {
        if (wishlistDto == null || wishlistDto.Count == 0)
            return 0;

        var ids = wishlistDto.Distinct().ToList();
        return await ctx.Products
            .AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .CountAsync();
    }

    public async Task RemoveFromWishlist(string userId, int productId)
    {
        var wishlistItem = await ctx.Wishlists
            .FirstOrDefaultAsync(wl => wl.UserId == userId && wl.ProductId == productId);
        if (wishlistItem != null)
        {
            ctx.Wishlists.Remove(wishlistItem);
            await ctx.SaveChangesAsync();
        }
    }

    public async Task<int> CountOFWishlistForSpecificUser(string userId)
    {
        return await ctx.Wishlists
            .AsNoTracking()
            .Where(w => w.UserId == userId)
            .CountAsync();
    }

    private async Task<List<ProductOverviewDto>> GetProductOverviewsAsync(IReadOnlyCollection<int> productIds, string languageCode)
    {
        if (productIds.Count == 0)
            return new List<ProductOverviewDto>();

        bool isArabic = string.Equals(languageCode, "ar", StringComparison.OrdinalIgnoreCase);

        return await ctx.Products
            .AsNoTracking()
            .Where(p => productIds.Contains(p.Id))
            .Select(p => new ProductOverviewDto
            {
                Id = p.Id,
                Name = isArabic ? p.Name : p.NameEN,
                Price = p.Price,
                PriceAfterDiscount = p.PriceAfterDiscount,
                ImageUrl = p.Images.Select(i => i.RelativePath).FirstOrDefault() ?? "No image",
                IsInWishList = true
            })
            .ToListAsync();
    }
}