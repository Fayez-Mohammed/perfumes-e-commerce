using Microsoft.EntityFrameworkCore;
using WallsShop.Context;
using WallsShop.DTO;

namespace WallsShop.Repository;

public class OfferRepository(WallShopContext ctx)
{
    public async Task<List<OfferReturnDto>> GetOffers(string languageCode = "ar")
    {
        var today = DateOnly.FromDateTime(DateTime.Now);

        var query = ctx.Offers
            .AsNoTracking()
            .Include(o => o.CategoryImage)
            .Where(o => o.IsActive && o.EndDate >= today);

        if (string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase))
        {
            return await query.Select(a => new OfferReturnDto
            {
                Id = a.Id,
                Description = a.Description,
                Name = a.Name,
                CategoryEN = a.CategoryImage != null ? a.CategoryImage.CategoryValue : null,
                CategoryValue = a.CategoryImage != null ? a.CategoryImage.CategoryValue : string.Empty,
                ImageUrl = a.ImageUrl,
                EndDate = a.EndDate
            }).ToListAsync();
        }

        return await query.Select(a => new OfferReturnDto
        {
            Id = a.Id,
            Description = a.ArabicDescription,
            Name = a.ArabicName,
            CategoryAR = a.CategoryImage != null ? a.CategoryImage.Category : null,
            CategoryValue = a.CategoryImage != null ? a.CategoryImage.CategoryValue : string.Empty,
            ImageUrl = a.ImageUrl,
            EndDate = a.EndDate
        }).ToListAsync();
    }
}
