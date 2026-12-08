using Microsoft.Extensions.Options;

namespace WallsShop.Services;

public interface IAuthCookieService
{
    void SetAuthCookies(HttpResponse response, string accessToken, string refreshToken);
    void ClearAuthCookies(HttpResponse response);
}

/// <summary>
/// Manages HttpOnly access and refresh token cookies using configured AuthCookies settings.
/// </summary>
public class AuthCookieService : IAuthCookieService
{
    private readonly AuthCookieSettings _settings;

    public AuthCookieService(IOptions<AuthCookieSettings> settings)
    {
        _settings = settings.Value;
    }

    public void SetAuthCookies(HttpResponse response, string accessToken, string refreshToken)
    {
        var accessExpires = DateTimeOffset.UtcNow.AddMinutes(_settings.AccessTokenExpirationMinutes);
        var refreshExpires = DateTimeOffset.UtcNow.AddDays(_settings.RefreshTokenExpirationDays);

        response.Cookies.Append(_settings.AccessTokenCookieName, accessToken, BuildCookieOptions(accessExpires));
        response.Cookies.Append(_settings.RefreshTokenCookieName, refreshToken, BuildCookieOptions(refreshExpires));
    }

    public void ClearAuthCookies(HttpResponse response)
    {
        var options = BuildCookieOptions();
        response.Cookies.Delete(_settings.AccessTokenCookieName, options);
        response.Cookies.Delete(_settings.RefreshTokenCookieName, options);
    }

    private CookieOptions BuildCookieOptions(DateTimeOffset? expires = null)
    {
        var sameSite = ParseSameSite(_settings.SameSite);
        // Browsers reject SameSite=None cookies unless Secure=true.
        var secure = sameSite == SameSiteMode.None || _settings.Secure;
        var domain = string.IsNullOrWhiteSpace(_settings.CookieDomain) ? null : _settings.CookieDomain.Trim();

        return new CookieOptions
        {
            HttpOnly = true,
            Secure = secure,
            SameSite = sameSite,
            Path = "/",
            Domain = domain,
            IsEssential = true,
            Expires = expires
        };
    }

    private static SameSiteMode ParseSameSite(string? value)
    {
        return (value ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "none" => SameSiteMode.None,
            "lax" => SameSiteMode.Lax,
            "strict" => SameSiteMode.Strict,
            _ => SameSiteMode.None
        };
    }
}
