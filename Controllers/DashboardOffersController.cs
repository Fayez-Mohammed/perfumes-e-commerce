using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Net;
using WallsShop.DTO;
using WallsShop.DTO.Dashboard;
using WallsShop.Entity;
using WallsShop.Repository.Dashboard;
using WallsShop.Services;

namespace WallsShop.Controllers.Dashboard;


[ApiController]
[Route("api/dashboard/[controller]")]
[Authorize(Roles = "Admin")]
public class DashboardOffersController : ControllerBase
{
    private const string DefaultFrontendUrl = "https://mariam-perfume.runasp.net";

    private readonly DashboardOfferRepository _repository;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DashboardOffersController> _logger;
    private readonly string _frontendUrl;

    public DashboardOffersController(
        DashboardOfferRepository repository,
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<DashboardOffersController> logger)
    {
        _repository = repository;
        _scopeFactory = scopeFactory;
        _logger = logger;

        var configuredFrontendUrl = configuration["FrontendSettings:BaseUrl"];
        _frontendUrl = string.IsNullOrWhiteSpace(configuredFrontendUrl)
            ? DefaultFrontendUrl
            : configuredFrontendUrl.Trim().TrimEnd('/');
    }

   
    /// <summary>Retrieves all dashboard offers.</summary>
    /// <returns>A JSON object containing the list of offers; 500 on failure.</returns>
    [HttpGet("GetOffers")]
    [ProducesResponseType(typeof(List<DashboardOfferDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(object), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetAllOffers()
    {
        try
        {
            var offers = await _repository.GetAllOffers();
            return Ok(new { success = true, data = offers });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching all offers");
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء جلب العروض" });
        }
    }

  
    /// <summary>Retrieves a single offer by its identifier.</summary>
    /// <param name="id">The identifier of the offer.</param>
    /// <returns>A JSON object containing the offer; 404 if not found; 500 on failure.</returns>
    [HttpGet("SpecificOffer")]
    [ProducesResponseType(typeof(DashboardOfferDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(object), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(object), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetOfferById([FromQuery] int id)
    {
        try
        {
            var offer = await _repository.GetOfferById(id);
            
            if (offer == null)
                return NotFound(new { success = false, message = "العرض غير موجود" });

            return Ok(new { success = true, data = offer });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching offer {OfferId}", id);
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء جلب العرض" });
        }
    }

  
    /// <summary>Creates a new offer and asynchronously emails registered customers when active.</summary>
    /// <param name="dto">The offer data, including any uploaded image.</param>
    /// <returns>The created offer as a JSON object; 400 for invalid data or creation failure; 404 if the offer cannot be retrieved afterwards; 500 on failure.</returns>
    [HttpPost]
    [ProducesResponseType(typeof(DashboardOfferDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(object), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(object), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> CreateOffer([FromForm] CreateUpdateOfferDto dto)
    {
        try
        {
            if (!ModelState.IsValid)
                return BadRequest(new { success = false, message = "بيانات غير صحيحة", errors = ModelState });

            var (success, message, offerId) = await _repository.CreateOffer(dto);

            if (!success)
                return BadRequest(new { success = false, message });

            if (dto.IsActive)
                SendOfferEmailInBackground(dto);

            return await GetOfferById(offerId ?? 0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating offer");
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء إنشاء العرض" });
        }
    }


    /// <summary>Updates an existing offer.</summary>
    /// <param name="id">The identifier of the offer to update.</param>
    /// <param name="dto">The updated offer data, including any uploaded image.</param>
    /// <returns>The updated offer as a JSON object; 400 for invalid data or update failure; 404 if the offer cannot be retrieved afterwards; 500 on failure.</returns>
    [HttpPut("UpdateOffer")]
    [ProducesResponseType(typeof(DashboardOfferDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(object), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(object), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> UpdateOffer([FromQuery] int id, [FromForm] CreateUpdateOfferDto dto)
    {
        try
        {
            if (!ModelState.IsValid)
                return BadRequest(new { success = false, message = "بيانات غير صحيحة", errors = ModelState });

            var (success, message, offerId) = await _repository.UpdateOffer(id, dto);

            if (!success)
                return BadRequest(new { success = false, message });

            return await GetOfferById(offerId ?? 0);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating offer {OfferId}", id);
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء تحديث العرض" });
        }
    }

   
    /// <summary>Deletes an offer.</summary>
    /// <param name="id">The identifier of the offer to delete.</param>
    /// <returns>A JSON object with a success or failure message; 400 if deletion fails; 500 on failure.</returns>
    [HttpDelete("DeleteOffer")]
    [ProducesResponseType(typeof(MessageResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(object), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(object), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(object), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(object), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DeleteOffer([FromQuery] int id)
    {
        try
        {
            var (success, message) = await _repository.DeleteOffer(id);

            if (!success)
                return BadRequest(new { success = false, message });

            return Ok(new { success = true, message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting offer {OfferId}", id);
            return StatusCode(500, new { success = false, message = "حدث خطأ أثناء حذف العرض" });
        }
    }

    private void SendOfferEmailInBackground(CreateUpdateOfferDto dto)
    {
        var titleAr = WebUtility.HtmlEncode(dto.TitleAR);
        var descAr = WebUtility.HtmlEncode(dto.DescriptionAR);
        var subject = $"🔥 عرض جديد: {dto.TitleAR}";
        var shopUrl = WebUtility.HtmlEncode(_frontendUrl);
        var currentYear = DateTime.UtcNow.Year;

        const string commonStyle = @"
        body { font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; background-color: #f6f6f6; margin: 0; padding: 0; }
        .container { max-width: 600px; margin: 20px auto; background-color: #ffffff; border-radius: 10px; box-shadow: 0 4px 15px rgba(0,0,0,0.1); overflow: hidden; }
        .header { background-color: #2c3e50; padding: 20px; text-align: center; }
        .header h1 { color: #ffffff; margin: 0; font-size: 24px; letter-spacing: 1px; }
        .content { padding: 30px; }
        .title { color: #e74c3c; font-size: 24px; font-weight: bold; margin-bottom: 15px; }
        .desc { color: #555555; font-size: 16px; line-height: 1.6; margin-bottom: 25px; }
        .date-badge { background-color: #fff3cd; color: #856404; padding: 12px; border-radius: 6px; display: inline-block; font-weight: bold; border: 1px solid #ffeeba; }
        .btn-wrap { text-align: center; margin-top: 30px; }
        .btn { background-color: #e74c3c; color: #ffffff !important; padding: 14px 30px; text-decoration: none; border-radius: 50px; font-weight: bold; font-size: 16px; display: inline-block; box-shadow: 0 4px 6px rgba(231, 76, 60, 0.3); }
        .footer { background-color: #eeeeee; padding: 15px; text-align: center; font-size: 12px; color: #999999; }
    ";

        var htmlMessage = $@"
        <!DOCTYPE html>
        <html lang='ar'>
        <head>
            <style>
                @import url('https://fonts.googleapis.com/css2?family=Cairo:wght@400;700&display=swap');
                {commonStyle}
                body, .container {{ font-family: 'Cairo', Tahoma, sans-serif; }}
            </style>
        </head>
        <body>
            <div class='container'>
                <div class='header'>
                    <h1>Mariam Perfumes</h1>
                </div>
                <div class='content' style='text-align: right; direction: rtl;'>
                    <div class='title'>{titleAr}</div>
                    <div class='desc'>{descAr}</div>
                    
                    <div class='date-badge'>
                        ⏳ ينتهي العرض في: {dto.EndDate:yyyy-MM-dd}
                    </div>

                    <div class='btn-wrap'>
                        <a href='{shopUrl}' class='btn'>تسوق الآن</a>
                    </div>
                </div>
                <div class='footer'>
                    <p>نتمنى لك تجربة تسوق ممتعة</p>
                    <p>© {currentYear} Mariam Perfumes. جميع الحقوق محفوظة.</p>
                </div>
            </div>
        </body>
        </html>";

        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var scopedUserManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
                var scopedEmailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
                var scopedLogger = scope.ServiceProvider.GetRequiredService<ILogger<DashboardOffersController>>();

                var usersEmails = await scopedUserManager.Users
                    .AsNoTracking()
                    .Where(u => u.Email != null && u.EmailConfirmed && !u.IsBlocked)
                    .Select(u => u.Email!)
                    .ToListAsync();

                foreach (var email in usersEmails)
                {
                    try
                    {
                        await scopedEmailService.SendEmailAsync(email, subject, htmlMessage);
                    }
                    catch (Exception ex)
                    {
                        scopedLogger.LogWarning(ex, "Failed to send offer email to {Email}", email);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast new offer emails");
            }
        });
    }
}
