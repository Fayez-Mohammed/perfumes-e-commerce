namespace WallsShop.Helpers;

/// <summary>
/// Helpers for validating, storing, and safely deleting locally hosted media files under wwwroot.
/// </summary>
public static class LocalMediaHelper
{
    public static readonly string[] AllowedImageExtensions =
        [".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif", ".svg"];

    public static bool IsAllowedExtension(IFormFile? file, string[] allowedExtensions)
    {
        if (file == null || file.Length <= 0)
            return false;

        var ext = Path.GetExtension(file.FileName);
        return !string.IsNullOrEmpty(ext) &&
               allowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }

    public static string GetWebRootPath(IWebHostEnvironment env) =>
        !string.IsNullOrWhiteSpace(env.WebRootPath)
            ? env.WebRootPath
            : Path.Combine(env.ContentRootPath, "wwwroot");

    public static async Task<string> SaveMediaFileAsync(
        IFormFile file,
        string relativeFolder,
        IWebHostEnvironment env,
        IConfiguration config)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var fileName = $"{Guid.NewGuid()}{ext}";
        var webRoot = GetWebRootPath(env);
        var uploadPath = Path.Combine(webRoot, relativeFolder);

        if (!Directory.Exists(uploadPath))
            Directory.CreateDirectory(uploadPath);

        var filePath = Path.Combine(uploadPath, fileName);
        await using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        var baseUrl = (config["ImageSettings:BaseUrl"] ?? string.Empty).TrimEnd('/');
        var urlFolder = relativeFolder.Replace(Path.DirectorySeparatorChar, '/').Trim('/');
        return $"{baseUrl}/{urlFolder}/{fileName}";
    }

    public static void DeleteLocalFile(string? mediaUrl, IWebHostEnvironment env, IConfiguration? config)
    {
        if (string.IsNullOrWhiteSpace(mediaUrl))
            return;

        try
        {
            string relativePath;
            if (Uri.TryCreate(mediaUrl, UriKind.Absolute, out var uri))
            {
                var configuredBaseUrl = config?["ImageSettings:BaseUrl"];
                if (!string.IsNullOrWhiteSpace(configuredBaseUrl) &&
                    Uri.TryCreate(configuredBaseUrl, UriKind.Absolute, out var baseUri) &&
                    !string.Equals(uri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                relativePath = uri.AbsolutePath.TrimStart('/');
            }
            else
            {
                relativePath = mediaUrl.TrimStart('/');
            }

            if (string.IsNullOrWhiteSpace(relativePath))
                return;

            var webRoot = Path.GetFullPath(GetWebRootPath(env));
            var webRootWithSeparator = webRoot.EndsWith(Path.DirectorySeparatorChar)
                ? webRoot
                : webRoot + Path.DirectorySeparatorChar;

            var candidatePath = Path.GetFullPath(
                Path.Combine(webRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));

            if (!candidatePath.StartsWith(webRootWithSeparator, StringComparison.OrdinalIgnoreCase))
                return;

            if (File.Exists(candidatePath))
                File.Delete(candidatePath);
        }
        catch
        {
            // Ignore cleanup errors for external or inaccessible URLs
        }
    }
}
