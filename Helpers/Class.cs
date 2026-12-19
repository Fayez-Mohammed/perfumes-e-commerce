using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;
using WallsShop.Context;

namespace WallsShop.Helpers
{
    public class BlockedUserMiddleware
    {
        private readonly RequestDelegate _next;

        public BlockedUserMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(
            HttpContext context,
            WallShopContext dbContext)
        {
            if (!(context.User.Identity?.IsAuthenticated ?? false))
            {
                await _next(context);
                return;
            }

            var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (string.IsNullOrEmpty(userId))
            {
                await WriteJsonErrorResponse(context, "Invalid Token", StatusCodes.Status401Unauthorized);
                return;
            }

            var userState = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.IsBlocked })
                .FirstOrDefaultAsync(context.RequestAborted);

            if (userState == null)
            {
                await WriteJsonErrorResponse(context, "User Not Found", StatusCodes.Status401Unauthorized);
                return;
            }

            if (userState.IsBlocked)
            {
                await WriteJsonErrorResponse(context, "User Is Blocked", StatusCodes.Status401Unauthorized);
                return;
            }

            await _next(context);
        }

        private static async Task WriteJsonErrorResponse(HttpContext context, string message, int statusCode)
        {
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/json";

            var response = new
            {
                success = false,
                message = message,
                statusCode = statusCode,
                error = "Unauthorized"
            };

            await context.Response.WriteAsync(JsonSerializer.Serialize(response));
        }
    }
}
