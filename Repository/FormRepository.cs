using Microsoft.EntityFrameworkCore;
using System.Net;
using WallsShop.Context;
using WallsShop.DTO;
using WallsShop.Entity;
using WallsShop.Services;

namespace WallsShop.Repository;

public class FormRepository(
    WallShopContext ctx,
    IServiceScopeFactory scopeFactory,
    ILogger<FormRepository> logger)
{
    public async Task<bool> CreateForm(FormDto form)
    {
        if (form == null || string.IsNullOrWhiteSpace(form.Message))
            return false;

        var formData = new Form
        {
            UserAddress = string.IsNullOrWhiteSpace(form.Address) ? "غير محدد" : form.Address.Trim(),
            PhoneNumber = form.PhoneNumber?.Trim(),
            Message = form.Message.Trim(),
            Date = DateOnly.FromDateTime(DateTime.UtcNow)
        };

        try
        {
            ctx.Forms.Add(formData);
            await ctx.SaveChangesAsync();

            NotifyAdminsInBackground(form);

            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to save contact form submission.");
            return false;
        }
    }

    private void NotifyAdminsInBackground(FormDto form)
    {
        var name = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(form.Name) ? "غير محدد" : form.Name.Trim());
        var phone = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(form.PhoneNumber) ? "غير محدد" : form.PhoneNumber.Trim());
        var address = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(form.Address) ? "غير محدد" : form.Address.Trim());
        var emailAddress = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(form.Email) ? "غير محدد" : form.Email.Trim());
        var encodedMessage = WebUtility.HtmlEncode((form.Message ?? string.Empty).Trim())
            .Replace("\r\n", "<br/>")
            .Replace("\n", "<br/>");
        var submittedAt = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm 'UTC'");

        _ = Task.Run(async () =>
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var scopedContext = scope.ServiceProvider.GetRequiredService<WallShopContext>();
                var scopedEmailService = scope.ServiceProvider.GetRequiredService<IEmailService>();

                var adminRoleId = await scopedContext.Roles
                    .AsNoTracking()
                    .Where(r => r.NormalizedName == "ADMIN")
                    .Select(r => r.Id)
                    .FirstOrDefaultAsync();

                if (adminRoleId == null)
                    return;

                var adminEmails = await scopedContext.UserRoles
                    .AsNoTracking()
                    .Where(ur => ur.RoleId == adminRoleId)
                    .Join(scopedContext.Users.AsNoTracking(), ur => ur.UserId, u => u.Id, (ur, u) => u.Email)
                    .Where(email => !string.IsNullOrEmpty(email))
                    .Distinct()
                    .ToListAsync();

                if (adminEmails.Count == 0)
                    return;

                const string subject = "🔔 رسالة تواصل جديدة - Mariam Perfumes";

                const string commonStyle = @"
                    body { font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; background-color: #f6f6f6; margin: 0; padding: 0; }
                    .container { max-width: 600px; margin: 20px auto; background-color: #ffffff; border-radius: 10px; box-shadow: 0 4px 15px rgba(0,0,0,0.1); overflow: hidden; }
                    .header { background-color: #34495e; padding: 20px; text-align: center; }
                    .header h1 { color: #ffffff; margin: 0; font-size: 24px; letter-spacing: 1px; }
                    .content { padding: 30px; text-align: right; direction: rtl; }
                    .title { color: #2980b9; font-size: 20px; font-weight: bold; margin-bottom: 20px; border-bottom: 2px solid #ecf0f1; padding-bottom: 10px; }
                    .info-box { background-color: #ecf0f1; padding: 15px; border-radius: 8px; margin-bottom: 20px; border-right: 4px solid #2980b9; }
                    .info-text { color: #333; font-size: 15px; line-height: 1.8; margin: 5px 0; }
                    .msg-box { background-color: #fff9c4; padding: 15px; border-radius: 8px; border: 1px dashed #f1c40f; color: #555; line-height: 1.6; }
                    .footer { background-color: #eeeeee; padding: 15px; text-align: center; font-size: 12px; color: #999999; }
                ";

                string htmlMessage = $@"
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
                            <h1>إشعار إداري - Mariam Perfumes</h1>
                        </div>
                        <div class='content'>
                            <div class='title'>يوجد استفسار جديد من عميل</div>
                            
                            <div class='info-box'>
                                <p class='info-text'>👤 <strong>الاسم:</strong> {name}</p>
                                <p class='info-text'>📞 <strong>رقم الهاتف:</strong> {phone}</p>
                                <p class='info-text'>📍 <strong>العنوان:</strong> {address}</p>
                                <p class='info-text'>📧 <strong>البريد الإلكتروني:</strong> {emailAddress}</p>
                                <p class='info-text'>📅 <strong>التاريخ:</strong> {submittedAt}</p>
                            </div>

                            <strong>نص الرسالة:</strong>
                            <div class='msg-box'>
                                {encodedMessage}
                            </div>
                        </div>
                        <div class='footer'>
                            <p>هذه الرسالة تم توليدها تلقائياً من نظام Mariam Perfumes.</p>
                        </div>
                    </div>
                </body>
                </html>";

                foreach (var email in adminEmails)
                {
                    try
                    {
                        await scopedEmailService.SendEmailAsync(email!, subject, htmlMessage);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Failed to send contact form notification email to admin {AdminEmail}.", email);
                    }
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error occurred while sending admin notification emails for contact form.");
            }
        });
    }
}