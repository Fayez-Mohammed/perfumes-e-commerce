namespace WallsShop.Services;

/// <summary>
/// Configuration settings for HttpOnly authentication cookies and token lifetimes.
/// Bound to the "AuthCookies" configuration section.
/// </summary>
public class AuthCookieSettings
{
    public string AccessTokenCookieName { get; set; } = "accessToken";
    public string RefreshTokenCookieName { get; set; } = "refreshToken";
    public int AccessTokenExpirationMinutes { get; set; } = 15;
    public int RefreshTokenExpirationDays { get; set; } = 7;

    /// <summary>SameSite cookie mode: "None" | "Lax" | "Strict".</summary>
    public string SameSite { get; set; } = "None";

    public bool Secure { get; set; } = true;
    public string? CookieDomain { get; set; } = null;
}
