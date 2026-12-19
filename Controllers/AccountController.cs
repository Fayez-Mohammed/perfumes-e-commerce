using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text;
using WallsShop.Context;
using WallsShop.DTO;
using WallsShop.DTO.OTP_Dtos;
using WallsShop.Entity;
using WallsShop.Repository;
using WallsShop.Services;
using ResetPasswordRequest = WallsShop.DTO.ResetPasswordRequest;

[ApiController]
[Route("api/[controller]")]
public class AccountController : ControllerBase
{
    private const string DefaultFrontendUrl = "https://mariam-perfume.runasp.net";
    private static readonly TimeSpan EmailCooldownDuration = TimeSpan.FromSeconds(60);

    private readonly UserManager<User> _userManager;
    private readonly SignInManager<User> _signInManager;
    private readonly ITokenService _tokenService;
    private readonly WallShopContext _context;
    private readonly IEmailService _emailService;
    private readonly CartService _cartService;
    private readonly WishlistRepository _wishlistService;
    private readonly ILogger<AccountController> _logger;
    private readonly IAuthCookieService _authCookieService;
    private readonly AuthCookieSettings _cookieSettings;
    private readonly IMemoryCache _cache;
    private readonly string _frontendUrl;

    public AccountController(
        UserManager<User> userManager,
        SignInManager<User> signInManager,
        ITokenService tokenService,
        WallShopContext context,
        IEmailService emailService,
        CartService cartService,
        WishlistRepository wishlistService,
        ILogger<AccountController> logger,
        IAuthCookieService authCookieService,
        IOptions<AuthCookieSettings> cookieSettings,
        IConfiguration configuration,
        IMemoryCache cache)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenService = tokenService;
        _context = context;
        _emailService = emailService;
        _cartService = cartService;
        _wishlistService = wishlistService;
        _logger = logger;
        _authCookieService = authCookieService;
        _cookieSettings = cookieSettings.Value;
        _cache = cache;

        var configuredFrontendUrl = configuration["FrontendSettings:BaseUrl"];
        _frontendUrl = string.IsNullOrWhiteSpace(configuredFrontendUrl)
            ? DefaultFrontendUrl
            : configuredFrontendUrl.Trim().TrimEnd('/');
    }

    /// <summary>
    /// Registers a new customer account and sends an email confirmation link.
    /// </summary>
    /// <param name="model">Registration data (email, password, display name, phone number).</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized confirmation message instructing the user to verify their email.</returns>
    [AllowAnonymous]
    [HttpPost("register")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Register([FromBody] RegisterDto model, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var email = model.Email.Trim();

        var existingUser = await _userManager.FindByEmailAsync(email);
        if (existingUser != null)
        {
            if (!existingUser.EmailConfirmed)
            {
                return BadRequest(new
                {
                    response = ar
                        ? "هذا البريد مسجل بالفعل ولكن لم يتم تأكيده. يرجى التحقق من بريدك أو إعادة إرسال رابط التفعيل."
                        : "This email is already registered but not confirmed yet. Please check your inbox or resend the confirmation email.",
                    code = "EMAIL_NOT_CONFIRMED"
                });
            }

            return BadRequest(new
            {
                response = ar ? "البريد الإلكتروني مستخدم بالفعل." : "Email is already in use.",
                code = "EMAIL_ALREADY_EXISTS"
            });
        }

        var user = new User
        {
            UserName = email,
            Email = email,
            Name = model.DisplayName.Trim(),
            PhoneNumber = model.PhoneNumber?.Trim()
        };

        var result = await _userManager.CreateAsync(user, model.Password);
        if (!result.Succeeded)
        {
            return BadRequest(new
            {
                response = string.Join(" ", result.Errors.Select(e => e.Description)),
                code = "REGISTRATION_FAILED",
                errors = result.Errors
            });
        }

        try
        {
            await SendConfirmationEmailAsync(user);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send confirmation email during registration for {Email}", email);

            var deleteResult = await _userManager.DeleteAsync(user);
            if (!deleteResult.Succeeded)
            {
                _logger.LogWarning(
                    "Could not delete newly created unconfirmed user {UserId} after email failure: {Errors}",
                    user.Id,
                    string.Join(", ", deleteResult.Errors.Select(e => e.Description)));
            }

            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                response = ar
                    ? "تعذر إرسال بريد التفعيل حالياً. يرجى المحاولة لاحقاً."
                    : "Could not send the confirmation email right now. Please try again later.",
                code = "EMAIL_SEND_FAILED"
            });
        }

        return Ok(new
        {
            response = ar
                ? "تم التسجيل بنجاح. يرجى التحقق من بريدك الإلكتروني لتأكيد حسابك."
                : "Registration successful. Please check your email to verify your account."
        });
    }

    /// <summary>
    /// Resends an account confirmation link to an unconfirmed user email address.
    /// </summary>
    /// <param name="model">The email address requesting a new confirmation link.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized confirmation status message.</returns>
    [AllowAnonymous]
    [HttpPost("resend-confirmation-email")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(object), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ResendConfirmationEmail(
        [FromBody] ResendConfirmationEmailDto model,
        [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var email = model.Email.Trim();
        var normalizedEmail = email.ToUpperInvariant();

        if (!TryCheckCooldown("resend-confirmation", normalizedEmail, out var remainingSeconds))
            return TooManyRequestsResponse(ar, remainingSeconds);

        var user = await _userManager.FindByEmailAsync(email);
        if (user == null || user.IsBlocked)
        {
            SetCooldown("resend-confirmation", normalizedEmail);
            return Ok(new
            {
                response = ar
                    ? "إذا كان البريد الإلكتروني مسجلاً وغير مؤكد، فقد تم إرسال رابط التفعيل."
                    : "If an unconfirmed account exists for this email, a confirmation link has been sent."
            });
        }

        if (user.EmailConfirmed)
        {
            return BadRequest(new
            {
                response = ar
                    ? "البريد الإلكتروني مؤكد بالفعل. يمكنك تسجيل الدخول الآن."
                    : "Your email is already confirmed. You can log in now.",
                code = "EMAIL_ALREADY_CONFIRMED"
            });
        }

        try
        {
            await SendConfirmationEmailAsync(user);
            SetCooldown("resend-confirmation", normalizedEmail);

            return Ok(new
            {
                response = ar
                    ? "تم إرسال رابط التفعيل إلى بريدك الإلكتروني."
                    : "A confirmation link has been sent to your email."
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to resend confirmation email for {Email}", email);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                response = ar
                    ? "تعذر إرسال بريد التفعيل حالياً. يرجى المحاولة لاحقاً."
                    : "Failed to send confirmation email right now. Please try again later.",
                code = "EMAIL_SEND_FAILED"
            });
        }
    }

    /// <summary>
    /// Confirms a user's email address using the token sent during registration.
    /// </summary>
    /// <param name="model">The email address and the email confirmation token.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized confirmation message indicating the verification result.</returns>
    [AllowAnonymous]
    [HttpPost("confirm-email")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ConfirmEmail([FromBody] ConfirmEmailDto model, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);

        if (string.IsNullOrWhiteSpace(model.Token) || string.IsNullOrWhiteSpace(model.Email))
        {
            return BadRequest(new
            {
                response = ar ? "معلمات غير صالحة." : "Invalid parameters.",
                code = "INVALID_PARAMETERS"
            });
        }

        var email = model.Email.Trim();
        var user = await _userManager.FindByEmailAsync(email);
        if (user == null)
        {
            return NotFound(new
            {
                response = ar ? "المستخدم غير موجود." : "User not found.",
                code = "USER_NOT_FOUND"
            });
        }

        if (user.EmailConfirmed)
        {
            await EnsureUserRoleAsync(user);
            return Ok(new
            {
                response = ar
                    ? "البريد الإلكتروني مؤكد بالفعل. يمكنك تسجيل الدخول الآن."
                    : "Email is already verified. You can log in now.",
                code = "EMAIL_ALREADY_CONFIRMED",
                alreadyConfirmed = true
            });
        }

        try
        {
            var decodedBytes = WebEncoders.Base64UrlDecode(model.Token.Trim());
            var actualToken = Encoding.UTF8.GetString(decodedBytes);

            var result = await _userManager.ConfirmEmailAsync(user, actualToken);
            if (result.Succeeded)
            {
                await EnsureUserRoleAsync(user);
                return Ok(new
                {
                    response = ar ? "تم التحقق من البريد الإلكتروني!" : "Email verified!"
                });
            }

            return BadRequest(new
            {
                response = ar
                    ? "رابط التأكيد غير صالح أو منتهي الصلاحية. يرجى طلب رابط جديد."
                    : "The confirmation link is invalid or has expired. Please request a new one.",
                code = "INVALID_OR_EXPIRED_TOKEN",
                errors = result.Errors
            });
        }
        catch (FormatException)
        {
            return BadRequest(new
            {
                response = ar
                    ? "تنسيق الرمز غير صالح. تأكد من عدم تعديل الرابط."
                    : "The token format is invalid. Ensure the link wasn't modified.",
                code = "INVALID_TOKEN_FORMAT"
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Invalid confirmation token format for {Email}", email);
            return BadRequest(new
            {
                response = ar
                    ? "تنسيق الرمز غير صالح. تأكد من عدم تعديل الرابط."
                    : "The token format is invalid. Ensure the link wasn't modified.",
                code = "INVALID_TOKEN_FORMAT"
            });
        }
    }

    /// <summary>
    /// Authenticates a user, sets HttpOnly access and refresh token cookies, and merges any guest cart and wishlist data into the account.
    /// </summary>
    /// <param name="loginDto">Login credentials, plus optional guest cart and wishlist items to merge.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>The authenticated user's email, display name, and roles under AuthResponseDto.</returns>
    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Login([FromBody] LoginDto loginDto, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var email = loginDto.Email.Trim();

        try
        {
            var user = await _userManager.FindByEmailAsync(email);
            if (user == null)
            {
                return Unauthorized(new
                {
                    response = ar ? "البريد الإلكتروني أو كلمة المرور غير صحيحة" : "Email Or Password Is Invalid",
                    code = "INVALID_CREDENTIALS"
                });
            }

            if (user.IsBlocked)
            {
                return Unauthorized(new
                {
                    response = ar
                        ? "تم حظر حسابك. يرجى الاتصال بالدعم للحصول على المساعدة."
                        : "Your account has been blocked. Please contact support for assistance.",
                    code = "ACCOUNT_BLOCKED"
                });
            }

            var passwordValid = await _userManager.CheckPasswordAsync(user, loginDto.Password);
            if (!passwordValid)
            {
                return Unauthorized(new
                {
                    response = ar ? "البريد الإلكتروني أو كلمة المرور غير صحيحة" : "Email Or Password Is Invalid",
                    code = "INVALID_CREDENTIALS"
                });
            }

            if (!user.EmailConfirmed)
            {
                return Unauthorized(new
                {
                    response = ar
                        ? "البريد الإلكتروني غير مؤكد. يرجى التحقق من بريدك الإلكتروني قبل تسجيل الدخول."
                        : "Email not confirmed. Please verify your email before logging in.",
                    code = "EMAIL_NOT_CONFIRMED"
                });
            }

            if (loginDto.Item?.Items != null)
            {
                foreach (var item in loginDto.Item.Items)
                    await _cartService.AddToCart(user.Id, item);
            }

            if (loginDto.Wishlist?.ProductIds?.Any() == true)
                await _wishlistService.AddToWishlist(loginDto.Wishlist, user.Id);

            if (Request.Cookies.TryGetValue(_cookieSettings.RefreshTokenCookieName, out var oldRawRefreshToken) &&
                !string.IsNullOrWhiteSpace(oldRawRefreshToken))
            {
                var oldHash = _tokenService.HashToken(oldRawRefreshToken);
                var oldToken = await _context.RefreshTokens
                    .FirstOrDefaultAsync(rt => rt.TokenHash == oldHash && rt.RevokedAt == null);
                if (oldToken != null)
                {
                    oldToken.RevokedAt = DateTime.UtcNow;
                    oldToken.RevokedReason = "Replaced on new login";
                }
            }

            var roles = await IssueAndSetAuthSessionAsync(user);

            return Ok(new AuthResponseDto
            {
                Email = user.Email ?? string.Empty,
                Name = user.Name,
                Roles = roles
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during login for email: {Email}", email);
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                response = ar
                    ? "حدث خطأ غير متوقع أثناء تسجيل الدخول. يرجى المحاولة لاحقاً."
                    : "An unexpected error occurred during login. Please try again later.",
                code = "SERVER_ERROR"
            });
        }
    }

    /// <summary>
    /// Rotates the HttpOnly refresh token cookie and issues a new short-lived access token cookie.
    /// Detects refresh token reuse and revokes all active tokens for the affected user.
    /// </summary>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>The authenticated user's email, display name, and roles under AuthResponseDto.</returns>
    [AllowAnonymous]
    [HttpPost("refresh-token")]
    [ProducesResponseType(typeof(AuthResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> RefreshToken([FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);

        try
        {
            if (!Request.Cookies.TryGetValue(_cookieSettings.RefreshTokenCookieName, out var rawRefreshToken) ||
                string.IsNullOrWhiteSpace(rawRefreshToken))
            {
                return Unauthorized(new
                {
                    response = ar ? "رمز التحديث مفقود." : "Refresh token is missing.",
                    code = "REFRESH_TOKEN_MISSING"
                });
            }

            var tokenHash = _tokenService.HashToken(rawRefreshToken);
            var existingToken = await _context.RefreshTokens
                .Include(rt => rt.User)
                .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash);

            if (existingToken == null)
            {
                _authCookieService.ClearAuthCookies(Response);
                return Unauthorized(new
                {
                    response = ar ? "رمز التحديث غير صالح." : "Invalid refresh token.",
                    code = "REFRESH_TOKEN_INVALID"
                });
            }

            if (existingToken.IsRevoked)
            {
                _logger.LogWarning("Refresh token reuse detected for user {UserId}", existingToken.UserId);
                await _context.RevokeActiveRefreshTokensAsync(existingToken.UserId, "Refresh token reuse detected");
                _authCookieService.ClearAuthCookies(Response);
                return Unauthorized(new
                {
                    response = ar
                        ? "تم اكتشاف إعادة استخدام رمز التحديث. يرجى تسجيل الدخول مرة أخرى."
                        : "Refresh token reuse detected. Please log in again.",
                    code = "REFRESH_TOKEN_REUSED"
                });
            }

            if (existingToken.User?.IsBlocked == true)
            {
                _authCookieService.ClearAuthCookies(Response);
                return Unauthorized(new
                {
                    response = ar
                        ? "تم حظر حسابك. يرجى الاتصال بالدعم للحصول على المساعدة."
                        : "Your account has been blocked. Please contact support for assistance.",
                    code = "ACCOUNT_BLOCKED"
                });
            }

            if (existingToken.IsExpired ||
                existingToken.User == null ||
                !existingToken.User.EmailConfirmed)
            {
                _authCookieService.ClearAuthCookies(Response);
                return Unauthorized(new
                {
                    response = ar
                        ? "انتهت صلاحية الجلسة. يرجى تسجيل الدخول مرة أخرى."
                        : "Session expired or invalid. Please log in again.",
                    code = "SESSION_EXPIRED"
                });
            }

            var roles = await IssueAndSetAuthSessionAsync(existingToken.User, existingToken);

            return Ok(new AuthResponseDto
            {
                Email = existingToken.User.Email ?? string.Empty,
                Name = existingToken.User.Name,
                Roles = roles
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred during refresh token rotation");
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                response = ar
                    ? "حدث خطأ غير متوقع أثناء تجديد الجلسة. يرجى المحاولة لاحقاً."
                    : "An unexpected error occurred while refreshing the session. Please try again later.",
                code = "SERVER_ERROR"
            });
        }
    }

    /// <summary>
    /// Signs the user out, revokes the current refresh token if present, and clears auth cookies.
    /// </summary>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A confirmation message indicating the user has logged out.</returns>
    [AllowAnonymous]
    [HttpPost("logout")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Logout([FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);

        try
        {
            if (Request.Cookies.TryGetValue(_cookieSettings.RefreshTokenCookieName, out var rawRefreshToken) &&
                !string.IsNullOrWhiteSpace(rawRefreshToken))
            {
                var tokenHash = _tokenService.HashToken(rawRefreshToken);
                var existingToken = await _context.RefreshTokens
                    .FirstOrDefaultAsync(rt => rt.TokenHash == tokenHash);

                if (existingToken != null && existingToken.IsActive)
                {
                    existingToken.RevokedAt = DateTime.UtcNow;
                    existingToken.RevokedReason = "User logged out";
                    await _context.SaveChangesAsync();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to revoke refresh token during logout; clearing cookies anyway");
        }

        _authCookieService.ClearAuthCookies(Response);
        await _signInManager.SignOutAsync();
        return Ok(new
        {
            response = ar ? "تم تسجيل الخروج بنجاح." : "Logged out successfully"
        });
    }

    /// <summary>
    /// Gets the profile information of the currently authenticated user.
    /// </summary>
    /// <param name="LanguageCode">Language code used for localized error responses ("en" or "ar").</param>
    /// <returns>The user's name, email, phone number and roles under CurrentUserDto.</returns>
    [Authorize]
    [HttpGet("user-info")]
    [ProducesResponseType(typeof(CurrentUserDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetCurrentUser([FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new
            {
                response = ar ? "يجب تسجيل الدخول اولا" : "Unauthorized.",
                code = "UNAUTHORIZED"
            });
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            _authCookieService.ClearAuthCookies(Response);
            return Unauthorized(new
            {
                response = ar ? "المستخدم غير موجود." : "User not found.",
                code = "USER_NOT_FOUND"
            });
        }

        if (user.IsBlocked)
        {
            _authCookieService.ClearAuthCookies(Response);
            return Unauthorized(new
            {
                response = ar
                    ? "تم حظر حسابك. يرجى الاتصال بالدعم للحصول على المساعدة."
                    : "Your account has been blocked. Please contact support for assistance.",
                code = "ACCOUNT_BLOCKED"
            });
        }

        var role = (await _userManager.GetRolesAsync(user)).ToList();

        return Ok(new
        {
            user.Name,
            user.Email,
            user.PhoneNumber,
            role
        });
    }

    /// <summary>
    /// Updates the name and phone number of the currently authenticated user.
    /// </summary>
    /// <param name="updateUserDto">The new name and/or phone number.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized success message or validation errors.</returns>
    [Authorize]
    [HttpPut("update-user-info")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateUserInfo([FromBody] UpdateUserDto updateUserDto, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new
            {
                response = ar ? "يجب تسجيل الدخول اولا" : "Unauthorized.",
                code = "UNAUTHORIZED"
            });
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            return NotFound(new
            {
                response = ar ? "المستخدم غير موجود" : "User not found",
                code = "USER_NOT_FOUND"
            });
        }

        if (user.IsBlocked)
        {
            _authCookieService.ClearAuthCookies(Response);
            return Unauthorized(new
            {
                response = ar
                    ? "تم حظر حسابك. يرجى الاتصال بالدعم للحصول على المساعدة."
                    : "Your account has been blocked. Please contact support for assistance.",
                code = "ACCOUNT_BLOCKED"
            });
        }

        user.Name = updateUserDto.Name ?? user.Name;
        user.PhoneNumber = updateUserDto.PhoneNumber ?? user.PhoneNumber;

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            return BadRequest(new
            {
                response = string.Join(" ", result.Errors.Select(e => e.Description)),
                code = "UPDATE_FAILED",
                errors = result.Errors
            });
        }

        return Ok(new
        {
            response = ar ? "تم تحديث معلومات المستخدم بنجاح" : "User information updated successfully"
        });
    }

    /// <summary>
    /// Changes the password of the currently authenticated user, revokes other active sessions, and refreshes the current session's cookies.
    /// </summary>
    /// <param name="model">The old password and the new password.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized success message, or an error if the old password is incorrect.</returns>
    [Authorize]
    [HttpPost("change-password")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest model, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new
            {
                response = ar ? "يجب تسجيل الدخول اولا" : "Unauthorized.",
                code = "UNAUTHORIZED"
            });
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user == null)
        {
            _authCookieService.ClearAuthCookies(Response);
            return Unauthorized(new
            {
                response = ar ? "المستخدم غير موجود." : "User not found.",
                code = "USER_NOT_FOUND"
            });
        }

        if (user.IsBlocked)
        {
            _authCookieService.ClearAuthCookies(Response);
            return Unauthorized(new
            {
                response = ar
                    ? "تم حظر حسابك. يرجى الاتصال بالدعم للحصول على المساعدة."
                    : "Your account has been blocked. Please contact support for assistance.",
                code = "ACCOUNT_BLOCKED"
            });
        }

        var result = await _userManager.ChangePasswordAsync(user, model.OldPassword, model.NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == "PasswordMismatch"))
            {
                return BadRequest(new
                {
                    response = ar
                        ? "كلمة المرور القديمة التي أدخلتها غير صحيحة."
                        : "The old password you entered is incorrect.",
                    code = "INVALID_OLD_PASSWORD"
                });
            }

            return BadRequest(new
            {
                response = string.Join(" ", result.Errors.Select(e => e.Description)),
                code = "PASSWORD_CHANGE_FAILED",
                errors = result.Errors
            });
        }

        await _context.RevokeActiveRefreshTokensAsync(user.Id, "Password changed");
        await IssueAndSetAuthSessionAsync(user);

        return Ok(new
        {
            response = ar ? "تم تحديث كلمة المرور بنجاح." : "Password updated successfully."
        });
    }

    /// <summary>
    /// Sends a password reset OTP to the user's email address.
    /// </summary>
    /// <param name="model">The email address of the account requesting a password reset.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized message indicating that an OTP was sent (or a generic message if the email does not exist).</returns>
    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(object), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgetPasswordDto model, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var email = model.Email.Trim();
        var normalizedEmail = email.ToUpperInvariant();

        if (!TryCheckCooldown("forgot-password", normalizedEmail, out var remainingSeconds))
            return TooManyRequestsResponse(ar, remainingSeconds);

        var genericResponse = ar
            ? "إذا كان بريدك الإلكتروني موجودًا، فقد تم إرسال OTP."
            : "If your email exists, an OTP has been sent.";

        var user = await _userManager.FindByEmailAsync(email);
        if (user == null || user.IsBlocked)
        {
            SetCooldown("forgot-password", normalizedEmail);
            return Ok(new { response = genericResponse });
        }

        try
        {
            var otp = await _userManager.GenerateTwoFactorTokenAsync(user, "Email");

            await _emailService.SendEmailAsync(
                user.Email!,
                "Reset Password OTP",
                $"Your password reset code is: {otp}. This code is valid for a short time. Do not share it with anyone.");

            SetCooldown("forgot-password", normalizedEmail);

            return Ok(new
            {
                response = genericResponse,
                Email = email
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send password reset OTP email for {Email}", email);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                response = ar
                    ? "تعذر إرسال رمز التحقق حالياً. يرجى المحاولة لاحقاً."
                    : "Failed to send OTP email right now. Please try again later.",
                code = "EMAIL_SEND_FAILED"
            });
        }
    }

    /// <summary>
    /// Verifies a password reset OTP and issues a password reset token.
    /// </summary>
    /// <param name="model">The email address and the OTP code to verify.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized verification message and the password reset token under VerifyOtpResponseDto.</returns>
    [AllowAnonymous]
    [HttpPost("verify-otp")]
    [ProducesResponseType(typeof(VerifyOtpResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpRequest model, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var email = model.Email.Trim();

        var user = await _userManager.FindByEmailAsync(email);
        if (user == null)
        {
            return BadRequest(new
            {
                response = ar ? "طلب غير صالح." : "Invalid request.",
                code = "INVALID_REQUEST"
            });
        }

        if (user.IsBlocked)
        {
            return Unauthorized(new
            {
                response = ar
                    ? "تم حظر حسابك. يرجى الاتصال بالدعم للحصول على المساعدة."
                    : "Your account has been blocked. Please contact support for assistance.",
                code = "ACCOUNT_BLOCKED"
            });
        }

        var isValid = await _userManager.VerifyTwoFactorTokenAsync(user, "Email", model.Otp.Trim());
        if (!isValid)
        {
            return BadRequest(new
            {
                response = ar ? "OTP غير صالح أو منتهي الصلاحية." : "Invalid or expired OTP.",
                code = "INVALID_OR_EXPIRED_OTP"
            });
        }

        var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
        var message = ar ? "تم التحقق من OTP." : "OTP Verified.";

        return Ok(new
        {
            Message = message,
            response = message,
            ResetToken = resetToken
        });
    }

    /// <summary>
    /// Resends a new password reset OTP to the user's email address.
    /// </summary>
    /// <param name="model">The email address of the account requesting a new OTP.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized message indicating that a new OTP was sent (or a generic message if the email does not exist).</returns>
    [AllowAnonymous]
    [HttpPost("resend-otp")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(object), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ResendOtp([FromBody] ResendOtpRequest model, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var email = model.Email.Trim();
        var normalizedEmail = email.ToUpperInvariant();

        if (!TryCheckCooldown("resend-otp", normalizedEmail, out var remainingSeconds))
            return TooManyRequestsResponse(ar, remainingSeconds);

        var genericResponse = ar
            ? "تم إعادة إرسال OTP إذا كان الحساب موجودًا."
            : "OTP resent if account exists.";

        var user = await _userManager.FindByEmailAsync(email);
        if (user == null || user.IsBlocked)
        {
            SetCooldown("resend-otp", normalizedEmail);
            return Ok(new { response = genericResponse });
        }

        try
        {
            var otp = await _userManager.GenerateTwoFactorTokenAsync(user, "Email");

            await _emailService.SendEmailAsync(
                user.Email!,
                "New OTP Code",
                $"Your new password reset code is: {otp}. This code is valid for a short time. Do not share it with anyone.");

            SetCooldown("resend-otp", normalizedEmail);

            return Ok(new { response = genericResponse });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to resend OTP email for {Email}", email);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                response = ar
                    ? "تعذر إرسال رمز التحقق حالياً. يرجى المحاولة لاحقاً."
                    : "Failed to send OTP email right now. Please try again later.",
                code = "EMAIL_SEND_FAILED"
            });
        }
    }

    /// <summary>
    /// Resets the user's password using the token obtained from OTP verification.
    /// </summary>
    /// <param name="model">The email address, reset token and new password.</param>
    /// <param name="LanguageCode">Language code used for localized responses ("en" or "ar").</param>
    /// <returns>A localized success message or the password reset validation errors.</returns>
    [AllowAnonymous]
    [HttpPost("reset-password")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest model, [FromQuery] string LanguageCode = "en")
    {
        var ar = IsArabic(LanguageCode);
        var email = model.Email.Trim();

        var user = await _userManager.FindByEmailAsync(email);
        if (user == null)
        {
            return BadRequest(new
            {
                response = ar ? "طلب غير صالح." : "Invalid Request",
                code = "INVALID_REQUEST"
            });
        }

        if (user.IsBlocked)
        {
            return Unauthorized(new
            {
                response = ar
                    ? "تم حظر حسابك. يرجى الاتصال بالدعم للحصول على المساعدة."
                    : "Your account has been blocked. Please contact support for assistance.",
                code = "ACCOUNT_BLOCKED"
            });
        }

        var result = await _userManager.ResetPasswordAsync(user, model.Token, model.NewPassword);
        if (result.Succeeded)
        {
            await _context.RevokeActiveRefreshTokensAsync(user.Id, "Password reset");
            _authCookieService.ClearAuthCookies(Response);
            return Ok(new
            {
                response = ar ? "تم إعادة تعيين كلمة المرور بنجاح." : "Your password has been reset successfully."
            });
        }

        return BadRequest(new
        {
            response = string.Join(" ", result.Errors.Select(e => e.Description)),
            code = "RESET_PASSWORD_FAILED",
            errors = result.Errors
        });
    }

    private static bool IsArabic(string? languageCode) =>
        string.Equals(languageCode?.Trim(), "ar", StringComparison.OrdinalIgnoreCase);

    private async Task EnsureUserRoleAsync(User user)
    {
        if (!await _userManager.IsInRoleAsync(user, "User"))
        {
            await _userManager.AddToRoleAsync(user, "User");
        }
    }

    private async Task<List<string>> IssueAndSetAuthSessionAsync(User user, RefreshToken? tokenToRotate = null)
    {
        var accessToken = await _tokenService.CreateToken(user);
        var rawRefreshToken = _tokenService.GenerateRefreshToken();
        var refreshTokenHash = _tokenService.HashToken(rawRefreshToken);

        if (tokenToRotate != null)
        {
            tokenToRotate.RevokedAt = DateTime.UtcNow;
            tokenToRotate.RevokedReason = "Rotated";
            tokenToRotate.ReplacedByTokenHash = refreshTokenHash;
        }

        var refreshToken = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(_cookieSettings.RefreshTokenExpirationDays)
        };

        await _context.RefreshTokens.AddAsync(refreshToken);
        await _context.SaveChangesAsync();

        _authCookieService.SetAuthCookies(Response, accessToken, rawRefreshToken);

        return (await _userManager.GetRolesAsync(user)).ToList();
    }

    private bool TryCheckCooldown(string purpose, string normalizedEmail, out int remainingSeconds)
    {
        var key = $"email-cooldown:{purpose}:{normalizedEmail}";
        if (_cache.TryGetValue(key, out DateTimeOffset expiresAt) && expiresAt > DateTimeOffset.UtcNow)
        {
            remainingSeconds = Math.Max(1, (int)Math.Ceiling((expiresAt - DateTimeOffset.UtcNow).TotalSeconds));
            return false;
        }

        remainingSeconds = 0;
        return true;
    }

    private void SetCooldown(string purpose, string normalizedEmail)
    {
        var key = $"email-cooldown:{purpose}:{normalizedEmail}";
        var expiresAt = DateTimeOffset.UtcNow.Add(EmailCooldownDuration);
        _cache.Set(key, expiresAt, expiresAt);
    }

    private ObjectResult TooManyRequestsResponse(bool ar, int remainingSeconds) =>
        StatusCode(StatusCodes.Status429TooManyRequests, new
        {
            response = ar
                ? "يرجى الانتظار دقيقة قبل إعادة المحاولة."
                : "Please wait a minute before requesting another email.",
            code = "TOO_MANY_REQUESTS",
            retryAfterSeconds = remainingSeconds
        });

    private async Task SendConfirmationEmailAsync(User user)
    {
        var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var confirmBaseUrl = _frontendUrl.EndsWith("/confirm-email", StringComparison.OrdinalIgnoreCase)
            ? _frontendUrl
            : $"{_frontendUrl}/confirm-email";
        var callbackUrl = $"{confirmBaseUrl}?token={encodedToken}&email={Uri.EscapeDataString(user.Email!)}";

        var htmlMessage = $@"
<!DOCTYPE html>
<html lang='en'>
<head>
    <meta charset='UTF-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
    <title>Confirm Your Mariam Perfumes Account</title>
</head>

<body style='margin:0; padding:0; background-color:#f5f3ef; font-family:Arial, Helvetica, sans-serif; color:#2c2926;'>

    <table width='100%' cellpadding='0' cellspacing='0' border='0' style='background-color:#f5f3ef; padding:40px 15px;'>
        <tr>
            <td align='center'>

                <table width='600' cellpadding='0' cellspacing='0' border='0'
                       style='max-width:600px; width:100%; background:#ffffff; border-radius:16px; overflow:hidden; box-shadow:0 8px 30px rgba(0,0,0,0.08);'>

                    <!-- Header -->
                    <tr>
                        <td align='center' style='background:#1f1d1a; padding:32px 20px;'>
                            <div style='font-size:30px; font-weight:bold; letter-spacing:3px; color:#ffffff;'>
                                MARIAM PERFUMES
                            </div>

                            <div style='font-size:12px; letter-spacing:4px; color:#c8a878; margin-top:7px;'>
                                PERFUMES
                            </div>
                        </td>
                    </tr>

                    <!-- Content -->
                    <tr>
                        <td style='padding:45px 40px 35px;'>

                            <h1 style='margin:0 0 18px; text-align:center; font-size:27px; color:#292621;'>
                                Welcome to Mariam Perfumes
                            </h1>

                            <p style='margin:0 0 15px; text-align:center; font-size:16px; line-height:1.7; color:#66615b;'>
                                Thank you for creating your account with us.
                            </p>

                            <p style='margin:0 0 30px; text-align:center; font-size:15px; line-height:1.7; color:#77716a;'>
                                Please confirm your email address to activate your account
                                and start exploring our premium perfume collection.
                            </p>

                            <!-- Button -->
                            <table cellpadding='0' cellspacing='0' border='0' align='center'>
                                <tr>
                                    <td align='center' style='border-radius:8px; background:#b08a5a;'>
                                        <a href='{callbackUrl}'
                                           style='display:inline-block; padding:15px 38px; font-size:15px; font-weight:bold; color:#ffffff; text-decoration:none; border-radius:8px;'>
                                            Confirm My Email
                                        </a>
                                    </td>
                                </tr>
                            </table>

                            <p style='margin:32px 0 8px; text-align:center; font-size:13px; color:#99938b;'>
                                Or copy and paste this link into your browser:
                            </p>

                            <p style='margin:0; text-align:center; font-size:12px; line-height:1.6; word-break:break-all;'>
                                <a href='{callbackUrl}' style='color:#a47d4d; text-decoration:none;'>
                                    {callbackUrl}
                                </a>
                            </p>

                            <div style='height:1px; background:#eeeae4; margin:32px 0;'></div>

                            <p style='margin:0; text-align:center; font-size:12px; line-height:1.6; color:#99938b;'>
                                If you did not create a Mariam Perfumes account, you can safely ignore this email.
                            </p>

                        </td>
                    </tr>

                    <!-- Footer -->
                    <tr>
                        <td align='center' style='background:#f8f6f2; padding:24px 20px;'>

                            <div style='font-size:13px; font-weight:bold; letter-spacing:2px; color:#3b3732;'>
                                MARIAM PERFUMES
                            </div>

                            <p style='margin:8px 0 0; font-size:11px; color:#99938b;'>
                                Premium perfumes • Signature fragrances • Crafted with passion
                            </p>

                            <p style='margin:12px 0 0; font-size:11px; color:#aaa49d;'>
                                © 2026 Mariam Perfumes. All rights reserved.
                            </p>

                        </td>
                    </tr>

                </table>

            </td>
        </tr>
    </table>

</body>
</html>";

        await _emailService.SendEmailAsync(
            user.Email!,
            "Confirm your Mariam Perfumes account",
            htmlMessage);
    }
}
