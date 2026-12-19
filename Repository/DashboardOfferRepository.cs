using Microsoft.EntityFrameworkCore;
using WallsShop.Context;
using WallsShop.DTO.Dashboard;
using WallsShop.Entity;
using WallsShop.Helpers;

namespace WallsShop.Repository.Dashboard;

public class DashboardOfferRepository
{
    private readonly WallShopContext _ctx;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _config;

    public DashboardOfferRepository(
        WallShopContext ctx,
        IWebHostEnvironment env,
        IConfiguration config)
    {
        _ctx = ctx;
        _env = env;
        _config = config;
    }

    public async Task<List<DashboardOfferDto>> GetAllOffers()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);

        return await _ctx.Offers
            .AsNoTracking()
            .OrderByDescending(o => o.Id)
            .Select(o => new DashboardOfferDto
            {
                Id = o.Id,
                TitleAR = o.ArabicName,
                TitleEN = o.Name,
                DescriptionAR = o.ArabicDescription,
                DescriptionEN = o.Description,
                StartDate = o.StartDate,
                EndDate = o.EndDate,
                IsActive = o.IsActive,
                IsRunning = o.IsActive && o.EndDate >= today,
                CategoryAR = o.CategoryImage != null && o.CategoryImage.Category != null
                    ? o.CategoryImage.Category.Replace("-", " ")
                    : string.Empty,
                CategoryEN = o.CategoryImage != null && o.CategoryImage.CategoryValue != null
                    ? o.CategoryImage.CategoryValue.Replace("-", " ")
                    : string.Empty,
                CategoryValue = o.CategoryImage != null
                    ? (o.CategoryImage.CategoryValue ?? string.Empty)
                    : string.Empty,
                ImageUrl = o.ImageUrl
            })
            .ToListAsync();
    }

    public async Task<DashboardOfferDto?> GetOfferById(int id)
    {
        if (id <= 0)
            return null;

        var today = DateOnly.FromDateTime(DateTime.Now);

        return await _ctx.Offers
            .AsNoTracking()
            .Where(o => o.Id == id)
            .Select(o => new DashboardOfferDto
            {
                Id = o.Id,
                TitleAR = o.ArabicName,
                TitleEN = o.Name,
                DescriptionAR = o.ArabicDescription,
                DescriptionEN = o.Description,
                StartDate = o.StartDate,
                EndDate = o.EndDate,
                IsActive = o.IsActive,
                IsRunning = o.IsActive && o.EndDate >= today,
                CategoryAR = o.CategoryImage != null && o.CategoryImage.Category != null
                    ? o.CategoryImage.Category.Replace("-", " ")
                    : string.Empty,
                CategoryEN = o.CategoryImage != null && o.CategoryImage.CategoryValue != null
                    ? o.CategoryImage.CategoryValue.Replace("-", " ")
                    : string.Empty,
                CategoryValue = o.CategoryImage != null
                    ? (o.CategoryImage.CategoryValue ?? string.Empty)
                    : string.Empty,
                ImageUrl = o.ImageUrl
            })
            .FirstOrDefaultAsync();
    }

    public async Task<(bool Success, string? Message, int? OfferId)> CreateOffer(CreateUpdateOfferDto dto)
    {
        var hasImageFile = dto.ImageFile is { Length: > 0 };
        var hasImageLink = !string.IsNullOrWhiteSpace(dto.ImageUrlLink);

        if (hasImageFile && !LocalMediaHelper.IsAllowedExtension(dto.ImageFile, LocalMediaHelper.AllowedImageExtensions))
            return (false, "صيغة الصورة غير مدعومة", null);

        string? savedImageUrl = null;

        try
        {
            CategoryImage? category = null;
            if (!string.IsNullOrWhiteSpace(dto.CategoryValue))
            {
                var normalizedCategory = dto.CategoryValue.Trim().Replace(" ", "-").ToLowerInvariant();
                category = await _ctx.CategoryImages
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.CategoryValue != null && c.CategoryValue.ToLower() == normalizedCategory);
            }

            if (hasImageFile)
            {
                savedImageUrl = await LocalMediaHelper.SaveMediaFileAsync(
                    dto.ImageFile!, Path.Combine("images", "offers"), _env, _config);
            }
            else if (hasImageLink)
            {
                savedImageUrl = dto.ImageUrlLink!.Trim();
            }

            var offer = new Offer
            {
                ArabicName = dto.TitleAR,
                Name = dto.TitleEN,
                ArabicDescription = dto.DescriptionAR,
                Description = dto.DescriptionEN,
                StartDate = dto.StartDate,
                EndDate = dto.EndDate,
                IsActive = dto.IsActive,
                CategoryFK = category?.Id,
                ImageUrl = savedImageUrl
            };

            _ctx.Offers.Add(offer);
            await _ctx.SaveChangesAsync();

            return (true, "تم إنشاء العرض بنجاح", offer.Id);
        }
        catch (Exception ex)
        {
            if (hasImageFile && savedImageUrl != null)
                LocalMediaHelper.DeleteLocalFile(savedImageUrl, _env, _config);

            return (false, $"خطأ في إنشاء العرض: {ex.Message}", null);
        }
    }

    public async Task<(bool Success, string? Message, int? OfferId)> UpdateOffer(int id, CreateUpdateOfferDto dto)
    {
        var hasImageFile = dto.ImageFile is { Length: > 0 };
        var hasImageLink = !string.IsNullOrWhiteSpace(dto.ImageUrlLink);

        if (hasImageFile && !LocalMediaHelper.IsAllowedExtension(dto.ImageFile, LocalMediaHelper.AllowedImageExtensions))
            return (false, "صيغة الصورة غير مدعومة", 0);

        string? newSavedImageUrl = null;

        try
        {
            var offer = await _ctx.Offers.FindAsync(id);
            if (offer == null)
                return (false, "العرض غير موجود", 0);

            CategoryImage? category = null;
            if (!string.IsNullOrWhiteSpace(dto.CategoryValue))
            {
                var normalizedCategory = dto.CategoryValue.Trim().Replace(" ", "-").ToLowerInvariant();
                category = await _ctx.CategoryImages
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.CategoryValue != null && c.CategoryValue.ToLower() == normalizedCategory);
            }

            var oldImageUrl = offer.ImageUrl;
            var replaceImage = hasImageFile || hasImageLink;

            offer.ArabicName = dto.TitleAR;
            offer.Name = dto.TitleEN;
            offer.ArabicDescription = dto.DescriptionAR;
            offer.Description = dto.DescriptionEN;
            offer.StartDate = dto.StartDate;
            offer.EndDate = dto.EndDate;
            offer.IsActive = dto.IsActive;
            offer.CategoryFK = category?.Id;

            if (hasImageFile)
            {
                newSavedImageUrl = await LocalMediaHelper.SaveMediaFileAsync(
                    dto.ImageFile!, Path.Combine("images", "offers"), _env, _config);
                offer.ImageUrl = newSavedImageUrl;
            }
            else if (hasImageLink)
            {
                offer.ImageUrl = dto.ImageUrlLink!.Trim();
            }

            _ctx.Offers.Update(offer);
            await _ctx.SaveChangesAsync();

            if (replaceImage)
                LocalMediaHelper.DeleteLocalFile(oldImageUrl, _env, _config);

            return (true, "تم تحديث العرض بنجاح", offer.Id);
        }
        catch (Exception ex)
        {
            if (newSavedImageUrl != null)
                LocalMediaHelper.DeleteLocalFile(newSavedImageUrl, _env, _config);

            return (false, $"خطأ في تحديث العرض: {ex.Message}", 0);
        }
    }

    public async Task<(bool Success, string? Message)> DeleteOffer(int id)
    {
        try
        {
            var offer = await _ctx.Offers.FindAsync(id);
            if (offer == null)
                return (false, "العرض غير موجود");

            var oldImageUrl = offer.ImageUrl;

            _ctx.Offers.Remove(offer);
            await _ctx.SaveChangesAsync();

            LocalMediaHelper.DeleteLocalFile(oldImageUrl, _env, _config);

            return (true, "تم حذف العرض بنجاح");
        }
        catch (Exception ex)
        {
            return (false, $"خطأ في حذف العرض: {ex.Message}");
        }
    }

    internal async Task<int> GetTotalOffersCount()
    {
        return await _ctx.Offers.CountAsync();
    }

    public async Task<List<Offer>> GetAllOffersAsync()
    {
        return await _ctx.Offers.AsNoTracking().ToListAsync();
    }
}
