using Microsoft.EntityFrameworkCore;
using WallsShop.Context;
using WallsShop.DTO.Dashboard;
using WallsShop.Entity;
using WallsShop.Helpers;

namespace WallsShop.Repository.Dashboard;

public class DashboardVideoRepository
{
    private static readonly string[] AllowedVideoExtensions = [".mp4", ".webm", ".mov"];
    private static readonly string[] AllowedCoverExtensions = [".jpg", ".jpeg", ".png", ".webp"];

    private readonly WallShopContext _ctx;
    private readonly IWebHostEnvironment _env;
    private readonly IConfiguration _config;

    public DashboardVideoRepository(
        WallShopContext ctx,
        IWebHostEnvironment env,
        IConfiguration config)
    {
        _ctx = ctx;
        _env = env;
        _config = config;
    }

    public async Task<List<DashboardVideoDto>> GetAllVideos()
    {
        return await _ctx.Videos
            .AsNoTracking()
            .OrderBy(v => v.DisplayOrder)
            .ThenByDescending(v => v.CreatedAt)
            .Select(v => new DashboardVideoDto
            {
                Id = v.Id,
                VideoUrl = v.VideoUrl,
                CoverImageUrl = v.CoverImageUrl,
                IsActive = v.IsActive,
                DisplayOrder = v.DisplayOrder,
                CreatedAt = v.CreatedAt
            })
            .ToListAsync();
    }

    public async Task<DashboardVideoDto?> GetVideoById(int id)
    {
        if (id <= 0)
            return null;

        return await _ctx.Videos
            .AsNoTracking()
            .Where(v => v.Id == id)
            .Select(v => new DashboardVideoDto
            {
                Id = v.Id,
                VideoUrl = v.VideoUrl,
                CoverImageUrl = v.CoverImageUrl,
                IsActive = v.IsActive,
                DisplayOrder = v.DisplayOrder,
                CreatedAt = v.CreatedAt
            })
            .FirstOrDefaultAsync();
    }

    public async Task<(bool Success, string? Message, int? VideoId)> CreateVideo(CreateUpdateVideoDto dto)
    {
        var hasVideoFile = dto.VideoFile is { Length: > 0 };
        var hasVideoLink = !string.IsNullOrWhiteSpace(dto.VideoUrlLink);
        if (!hasVideoFile && !hasVideoLink)
            return (false, "يجب توفير ملف فيديو أو رابط فيديو", null);

        var hasCoverFile = dto.CoverImageFile is { Length: > 0 };
        var hasCoverLink = !string.IsNullOrWhiteSpace(dto.CoverImageUrlLink);
        if (!hasCoverFile && !hasCoverLink)
            return (false, "يجب توفير صورة غلاف أو رابط صورة غلاف", null);

        if (hasVideoFile && !LocalMediaHelper.IsAllowedExtension(dto.VideoFile, AllowedVideoExtensions))
            return (false, "صيغة الفيديو غير مدعومة. الصيغ المسموحة: .mp4, .webm, .mov", null);

        if (hasCoverFile && !LocalMediaHelper.IsAllowedExtension(dto.CoverImageFile, AllowedCoverExtensions))
            return (false, "صيغة صورة الغلاف غير مدعومة. الصيغ المسموحة: .jpg, .jpeg, .png, .webp", null);

        string? savedVideoUrl = null;
        string? savedCoverUrl = null;

        try
        {
            savedVideoUrl = hasVideoFile
                ? await LocalMediaHelper.SaveMediaFileAsync(dto.VideoFile!, "videos", _env, _config)
                : dto.VideoUrlLink!.Trim();

            savedCoverUrl = hasCoverFile
                ? await LocalMediaHelper.SaveMediaFileAsync(dto.CoverImageFile!, Path.Combine("images", "videos"), _env, _config)
                : dto.CoverImageUrlLink!.Trim();

            var video = new Video
            {
                VideoUrl = savedVideoUrl,
                CoverImageUrl = savedCoverUrl,
                IsActive = dto.IsActive ?? true,
                DisplayOrder = dto.DisplayOrder ?? 0,
                CreatedAt = DateTime.UtcNow
            };

            _ctx.Videos.Add(video);
            await _ctx.SaveChangesAsync();

            return (true, "تم إنشاء الفيديو بنجاح", video.Id);
        }
        catch (Exception ex)
        {
            if (hasVideoFile && savedVideoUrl != null) LocalMediaHelper.DeleteLocalFile(savedVideoUrl, _env, _config);
            if (hasCoverFile && savedCoverUrl != null) LocalMediaHelper.DeleteLocalFile(savedCoverUrl, _env, _config);
            return (false, $"خطأ في إنشاء الفيديو: {ex.Message}", null);
        }
    }

    public async Task<(bool Success, string? Message, int? VideoId)> UpdateVideo(int id, CreateUpdateVideoDto dto)
    {
        string? newSavedVideoUrl = null;
        string? newSavedCoverUrl = null;

        var hasVideoFile = dto.VideoFile is { Length: > 0 };
        var hasVideoLink = !string.IsNullOrWhiteSpace(dto.VideoUrlLink);
        var hasCoverFile = dto.CoverImageFile is { Length: > 0 };
        var hasCoverLink = !string.IsNullOrWhiteSpace(dto.CoverImageUrlLink);

        if (hasVideoFile && !LocalMediaHelper.IsAllowedExtension(dto.VideoFile, AllowedVideoExtensions))
            return (false, "صيغة الفيديو غير مدعومة. الصيغ المسموحة: .mp4, .webm, .mov", 0);

        if (hasCoverFile && !LocalMediaHelper.IsAllowedExtension(dto.CoverImageFile, AllowedCoverExtensions))
            return (false, "صيغة صورة الغلاف غير مدعومة. الصيغ المسموحة: .jpg, .jpeg, .png, .webp", 0);

        try
        {
            var video = await _ctx.Videos.FindAsync(id);
            if (video == null)
                return (false, "الفيديو غير موجود", 0);

            var oldVideoUrl = video.VideoUrl;
            var oldCoverUrl = video.CoverImageUrl;
            var replaceVideo = hasVideoFile || hasVideoLink;
            var replaceCover = hasCoverFile || hasCoverLink;

            if (dto.IsActive.HasValue)
                video.IsActive = dto.IsActive.Value;

            if (dto.DisplayOrder.HasValue)
                video.DisplayOrder = dto.DisplayOrder.Value;

            if (hasVideoFile)
            {
                newSavedVideoUrl = await LocalMediaHelper.SaveMediaFileAsync(dto.VideoFile!, "videos", _env, _config);
                video.VideoUrl = newSavedVideoUrl;
            }
            else if (hasVideoLink)
            {
                video.VideoUrl = dto.VideoUrlLink!.Trim();
            }

            if (hasCoverFile)
            {
                newSavedCoverUrl = await LocalMediaHelper.SaveMediaFileAsync(dto.CoverImageFile!, Path.Combine("images", "videos"), _env, _config);
                video.CoverImageUrl = newSavedCoverUrl;
            }
            else if (hasCoverLink)
            {
                video.CoverImageUrl = dto.CoverImageUrlLink!.Trim();
            }

            _ctx.Videos.Update(video);
            await _ctx.SaveChangesAsync();

            if (replaceVideo) LocalMediaHelper.DeleteLocalFile(oldVideoUrl, _env, _config);
            if (replaceCover) LocalMediaHelper.DeleteLocalFile(oldCoverUrl, _env, _config);

            return (true, "تم تحديث الفيديو بنجاح", video.Id);
        }
        catch (Exception ex)
        {
            if (newSavedVideoUrl != null) LocalMediaHelper.DeleteLocalFile(newSavedVideoUrl, _env, _config);
            if (newSavedCoverUrl != null) LocalMediaHelper.DeleteLocalFile(newSavedCoverUrl, _env, _config);
            return (false, $"خطأ في تحديث الفيديو: {ex.Message}", 0);
        }
    }

    public async Task<(bool Success, string? Message)> DeleteVideo(int id)
    {
        try
        {
            var video = await _ctx.Videos.FindAsync(id);
            if (video == null)
                return (false, "الفيديو غير موجود");

            var videoUrl = video.VideoUrl;
            var coverUrl = video.CoverImageUrl;

            _ctx.Videos.Remove(video);
            await _ctx.SaveChangesAsync();

            LocalMediaHelper.DeleteLocalFile(videoUrl, _env, _config);
            LocalMediaHelper.DeleteLocalFile(coverUrl, _env, _config);

            return (true, "تم حذف الفيديو بنجاح");
        }
        catch (Exception ex)
        {
            return (false, $"خطأ في حذف الفيديو: {ex.Message}");
        }
    }
}
