using Microsoft.EntityFrameworkCore;
using WallsShop.Context;
using WallsShop.DTO.Dashboard;
using WallsShop.Entity;
using WallsShop.Helpers;

namespace WallsShop.Repository.Dashboard;

public class DashboardCategoryRepository
{
    private readonly WallShopContext _ctx;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _config;

    public DashboardCategoryRepository(
        WallShopContext ctx,
        IWebHostEnvironment env,
        IConfiguration config)
    {
        _ctx = ctx;
        _env = env;
        _config = config;
    }

    public async Task<List<DashboardCategoryDto>> GetAllCategories()
    {
        return await _ctx.CategoryImages
            .AsNoTracking()
            .Select(c => new DashboardCategoryDto
            {
                Id = c.Id,
                NameAR = c.Category != null ? c.Category.Replace("-", " ") : string.Empty,
                NameEN = c.CategoryValue != null ? c.CategoryValue.Replace("-", " ") : string.Empty,
                CategoryValue = c.CategoryValue ?? string.Empty,
                ImageUrl = c.Image ?? string.Empty
            })
            .OrderBy(c => c.NameAR)
            .ToListAsync();
    }

    public async Task<DashboardCategoryDto?> GetCategoryById(int id)
    {
        if (id <= 0)
            return null;

        return await _ctx.CategoryImages
            .AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new DashboardCategoryDto
            {
                Id = c.Id,
                NameAR = c.Category != null ? c.Category.Replace("-", " ") : string.Empty,
                NameEN = c.CategoryValue != null ? c.CategoryValue.Replace("-", " ") : string.Empty,
                CategoryValue = c.CategoryValue ?? string.Empty,
                ImageUrl = c.Image ?? string.Empty
            })
            .FirstOrDefaultAsync();
    }

    public async Task<(bool Success, string? Message, int? CategoryId)> CreateCategory(CreateUpdateCategoryDto dto)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.NameAR) || string.IsNullOrWhiteSpace(dto.NameEN))
            return (false, "يجب توفير اسم القسم بالعربية والإنجليزية", null);

        var hasImageFile = dto.ImageFile is { Length: > 0 };
        var hasImageLink = !string.IsNullOrWhiteSpace(dto.ImageUrlLink);
        if (!hasImageFile && !hasImageLink)
            return (false, "يجب توفير صورة للقسم", null);

        if (hasImageFile && !LocalMediaHelper.IsAllowedExtension(dto.ImageFile, LocalMediaHelper.AllowedImageExtensions))
            return (false, "صيغة الصورة غير مدعومة", null);

        var categoryValue = dto.NameEN.Trim().Replace(" ", "-").ToLowerInvariant();
        string? savedImageUrl = null;

        try
        {
            var exists = await _ctx.CategoryImages
                .AnyAsync(c => c.CategoryValue != null && c.CategoryValue.ToLower() == categoryValue);

            if (exists)
                return (false, $"القيمة ({dto.NameAR}, {dto.NameEN}), موجودة مسبقاً", null);

            savedImageUrl = hasImageFile
                ? await LocalMediaHelper.SaveMediaFileAsync(dto.ImageFile!, Path.Combine("images", "categories"), _env, _config)
                : dto.ImageUrlLink!.Trim();

            var category = new CategoryImage
            {
                Category = dto.NameAR.Trim().Replace(" ", "-"),
                CategoryValue = categoryValue,
                Image = savedImageUrl
            };

            _ctx.CategoryImages.Add(category);
            await _ctx.SaveChangesAsync();

            return (true, "تم إنشاء القسم بنجاح", category.Id);
        }
        catch (Exception ex)
        {
            if (hasImageFile && savedImageUrl != null)
                LocalMediaHelper.DeleteLocalFile(savedImageUrl, _env, _config);

            return (false, $"خطأ في إنشاء القسم: {ex.Message}", null);
        }
    }

    public async Task<(bool Success, string? Message, int? CategoryId)> UpdateCategory(int id, CreateUpdateCategoryDto dto)
    {
        if (dto == null)
            return (false, "بيانات غير صحيحة", 0);

        var hasImageFile = dto.ImageFile is { Length: > 0 };
        var hasImageLink = !string.IsNullOrWhiteSpace(dto.ImageUrlLink);

        if (hasImageFile && !LocalMediaHelper.IsAllowedExtension(dto.ImageFile, LocalMediaHelper.AllowedImageExtensions))
            return (false, "صيغة الصورة غير مدعومة", 0);

        string? newSavedImageUrl = null;

        try
        {
            var category = await _ctx.CategoryImages.FindAsync(id);
            if (category == null)
                return (false, "القسم غير موجود", 0);

            if (!string.IsNullOrWhiteSpace(dto.NameEN))
            {
                var categoryValue = dto.NameEN.Trim().Replace(" ", "-").ToLowerInvariant();
                var exists = await _ctx.CategoryImages
                    .AnyAsync(c => c.CategoryValue != null && c.CategoryValue.ToLower() == categoryValue && c.Id != id);

                if (exists)
                    return (false, $"القيمة ({categoryValue}) موجودة مسبقاً", 0);

                category.CategoryValue = categoryValue;
            }

            if (!string.IsNullOrWhiteSpace(dto.NameAR))
            {
                category.Category = dto.NameAR.Trim().Replace(" ", "-");
            }

            var oldImageUrl = category.Image;
            var replaceImage = hasImageFile || hasImageLink;

            if (hasImageFile)
            {
                newSavedImageUrl = await LocalMediaHelper.SaveMediaFileAsync(
                    dto.ImageFile!, Path.Combine("images", "categories"), _env, _config);
                category.Image = newSavedImageUrl;
            }
            else if (hasImageLink)
            {
                category.Image = dto.ImageUrlLink!.Trim();
            }

            _ctx.CategoryImages.Update(category);
            await _ctx.SaveChangesAsync();

            if (replaceImage)
                LocalMediaHelper.DeleteLocalFile(oldImageUrl, _env, _config);

            return (true, "تم تحديث القسم بنجاح", category.Id);
        }
        catch (Exception ex)
        {
            if (newSavedImageUrl != null)
                LocalMediaHelper.DeleteLocalFile(newSavedImageUrl, _env, _config);

            return (false, $"خطأ في تحديث القسم: {ex.Message}", 0);
        }
    }

    public async Task<(bool Success, string? Message)> DeleteCategory(int id)
    {
        try
        {
            var category = await _ctx.CategoryImages.FindAsync(id);
            if (category == null)
                return (false, "القسم غير موجود");

            var hasProducts = await _ctx.Products.AnyAsync(p => p.CategoryFK == id);
            if (hasProducts)
                return (false, "لا يمكن حذف القسم لأنه يحتوي على منتجات");

            var oldImageUrl = category.Image;

            _ctx.CategoryImages.Remove(category);
            await _ctx.SaveChangesAsync();

            LocalMediaHelper.DeleteLocalFile(oldImageUrl, _env, _config);

            return (true, "تم حذف القسم بنجاح");
        }
        catch (Exception ex)
        {
            return (false, $"خطأ في حذف القسم: {ex.Message}");
        }
    }

    internal async Task<int> GetTotalCategoriesCount()
    {
        return await _ctx.CategoryImages.CountAsync();
    }
}
