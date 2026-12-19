using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using WallsShop.Context;
using WallsShop.DTO;
using WallsShop.Entity;

namespace WallsShop.Repository;

public class ReviewRepository(WallShopContext ctx, ILogger<ReviewRepository> logger)
{
    public async Task<ReviewResponseDto?> CreateReview(ReviewDto review, ClaimsPrincipal User, UserManager<User> _userManager)
    {
        if (review == null || review.Comment == null || review.Rating < 0 || review.Rating > 5)
            return null;

        var user = await _userManager.GetUserAsync(User);
        if (user == null)
            return null;

        bool isadmin = await _userManager.IsInRoleAsync(user, "Admin");
        var product = await ctx.Products.FirstOrDefaultAsync(p => p.Id == review.ProductId);
        if (product == null)
            return null;

        try
        {
            product.TotalRatePeople += 1;
            product.RatingSum += review.Rating;
            product.AverageRate = product.TotalRatePeople > 0
                ? product.RatingSum / product.TotalRatePeople
                : 0;

            var newReview = new Review
            {
                ProductId = review.ProductId,
                UserFK = user.Id,
                Comment = review.Comment.Trim(),
                UserName = user.Name ?? user.UserName ?? string.Empty,
                ReviewDate = DateTime.UtcNow,
                Rate = review.Rating
            };
            ctx.Reviews.Add(newReview);
            await ctx.SaveChangesAsync();

            return await GetProductReviews(review.ProductId, user.Id, isadmin);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to create review for product {ProductId} by user {UserId}.", review.ProductId, user.Id);
            return null;
        }
    }

    public async Task<(DeleteReviewStatus Status, ReviewResponseDto? Response)> DeleteReview(int id, ClaimsPrincipal User, UserManager<User> _userManager)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null)
            return (DeleteReviewStatus.Forbidden, null);

        bool isadmin = await _userManager.IsInRoleAsync(user, "Admin");
        var review = await ctx.Reviews.FindAsync(id);

        if (review == null)
            return (DeleteReviewStatus.NotFound, null);

        if (review.UserFK != user.Id && !isadmin)
            return (DeleteReviewStatus.Forbidden, null);

        try
        {
            var product = await ctx.Products.FirstOrDefaultAsync(a => a.Id == review.ProductId);
            if (product == null)
                return (DeleteReviewStatus.NotFound, null);

            product.TotalRatePeople = Math.Max(0, product.TotalRatePeople - 1);
            product.RatingSum = product.TotalRatePeople > 0
                ? Math.Max(0m, product.RatingSum - review.Rate)
                : 0m;
            product.AverageRate = product.TotalRatePeople > 0
                ? product.RatingSum / product.TotalRatePeople
                : 0m;

            ctx.Reviews.Remove(review);
            await ctx.SaveChangesAsync();

            var res = await GetProductReviews(review.ProductId, user.Id, isadmin);
            return (DeleteReviewStatus.Success, res);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to delete review {ReviewId} by user {UserId}.", id, user.Id);
            return (DeleteReviewStatus.Error, null);
        }
    }

    public async Task<ReviewResponseDto?> GetProductReviews(int productId, string userId, bool isAdmin)
    {
        if (productId <= 0)
            return null;

        return await ctx.Products
            .AsNoTracking()
            .Where(a => a.Id == productId)
            .Select(a => new ReviewResponseDto
            {
                ProductId = a.Id,
                AverageRating = a.AverageRate,
                TotalReviews = a.TotalRatePeople,
                SingleReviews = a.Reviews
                    .OrderByDescending(r => r.ReviewDate)
                    .Select(r => new SingleReviewDto
                    {
                        Id = r.Id,
                        UserName = r.User != null ? (r.User.Name ?? r.UserName) : r.UserName,
                        Comment = r.Comment,
                        Date = r.ReviewDate,
                        CanBeDeleted = r.UserFK == userId || isAdmin,
                        Rate = r.Rate
                    }).ToList()
            })
            .FirstOrDefaultAsync();
    }

    public async Task<List<ReviewResponseDto2>> GetAllReviewsWithDetailsAsync(string LanguageCode)
    {
        bool isArabic = string.Equals(LanguageCode, "ar", StringComparison.OrdinalIgnoreCase);

        var query = from r in ctx.Reviews
                    join u in ctx.Users on r.UserFK equals u.Id
                    join p in ctx.Products on r.ProductId equals p.Id
                    orderby r.ReviewDate descending
                    select new ReviewResponseDto2
                    {
                        Id = r.Id,
                        Comment = r.Comment,
                        UserName = r.UserName,
                        Email = u.Email,
                        PhoneNumber = u.PhoneNumber,
                        ProductId = p.Id,
                        ProductName = isArabic ? p.Name : p.NameEN,
                        ReviewDate = r.ReviewDate,
                        Rate = r.Rate
                    };

        return await query.AsNoTracking().ToListAsync();
    }

    public async Task<List<PublicReviewDto>> GetTop10ReviewsAsync(string languageCode = "en")
    {
        bool isArabic = string.Equals(languageCode, "ar", StringComparison.OrdinalIgnoreCase);

        var query = from r in ctx.Reviews
                    join u in ctx.Users on r.UserFK equals u.Id
                    join p in ctx.Products on r.ProductId equals p.Id
                    orderby r.Rate descending, r.ReviewDate descending
                    select new PublicReviewDto
                    {
                        Id = r.Id,
                        UserName = u.Name ?? r.UserName,
                        Comment = r.Comment,
                        ProductId = p.Id,
                        ProductName = isArabic ? p.Name : p.NameEN,
                        ProductPrice = p.Price,
                        ProductPriceAfterDiscount = p.PriceAfterDiscount,
                        ProductImageUrl = p.Images.Select(i => i.RelativePath).FirstOrDefault(),
                        ReviewDate = r.ReviewDate,
                        Rate = r.Rate
                    };

        return await query.AsNoTracking().Take(10).ToListAsync();
    }
}

public enum DeleteReviewStatus
{
    Success,
    NotFound,
    Forbidden,
    Error
}
