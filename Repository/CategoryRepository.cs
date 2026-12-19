using Microsoft.EntityFrameworkCore;
using WallsShop.Context;
using WallsShop.DTO;

namespace WallsShop.Repository;

public class CategoryRepository(WallShopContext ctx)
{
    public async Task<List<CategoryResponseDto>> GetCategories(string? languageCode)
    {
        var isEnglish = string.Equals(languageCode?.Trim(), "en", StringComparison.OrdinalIgnoreCase);

        return await ctx.CategoryImages
            .AsNoTracking()
            .Select(a => new CategoryResponseDto()
            {
                Category = isEnglish
                    ? (a.CategoryValue ?? string.Empty).Replace("-", " ")
                    : (a.Category ?? string.Empty).Replace("-", " "),
                CategoryValue = a.CategoryValue,
                CategoryImage = a.Image
            })
            .ToListAsync();
    }
}
