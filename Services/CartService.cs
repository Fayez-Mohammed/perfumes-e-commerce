using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using WallsShop.Context;
using WallsShop.DTO;

namespace WallsShop.Services;

public class CartService
{
    private readonly ConcurrentDictionary<string, CachedCart> _carts = new();
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<CartService> _logger;

    public CartService(IServiceProvider serviceProvider, ILogger<CartService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    private static decimal ResolveUnitPrice(decimal? variantPrice, decimal priceAfterDiscount, decimal price) =>
        variantPrice is > 0
            ? variantPrice.Value
            : (priceAfterDiscount > 0 ? priceAfterDiscount : price);

    private static decimal ResolveOriginalPrice(decimal? variantPriceBeforeDiscount, decimal? variantPrice, bool hasVariant, decimal price) =>
        hasVariant
            ? (variantPriceBeforeDiscount is > 0
                ? variantPriceBeforeDiscount.Value
                : (variantPrice is > 0 ? variantPrice.Value : price))
            : price;

    public async Task AddToCart(string? userId, CartItem item)
    {
        if (string.IsNullOrEmpty(userId) || item == null || item.Quantity <= 0)
            return;

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<WallShopContext>();

            var product = await context.Products
                .AsNoTracking()
                .Where(p => p.Id == item.ProductId)
                .Select(p => new
                {
                    p.Id,
                    p.Name,
                    p.Price,
                    p.PriceAfterDiscount,
                    ImageUrl = p.Images.Select(i => i.RelativePath).FirstOrDefault(),
                    Variant = p.Variants
                        .Where(v => v.Id == item.VariantId)
                        .Select(v => new
                        {
                            v.Id,
                            v.Size,
                            v.Type,
                            v.Price,
                            v.PriceBeforeDiscount
                        })
                        .FirstOrDefault(),
                    Color = p.NewProductColors
                        .Where(c => c.ColorId == item.ColorId && c.Color != null)
                        .Select(c => new
                        {
                            c.Color.ColorName,
                            c.Color.EnglishColor
                        })
                        .FirstOrDefault()
                })
                .FirstOrDefaultAsync();

            if (product == null)
                return;

            if (item.VariantId != 0 && product.Variant == null)
                return;

            var cachedCart = _carts.GetOrAdd(userId, _ => new CachedCart());
            var variant = product.Variant;

            var newItem = new CartItem
            {
                ProductId = item.ProductId,
                VariantId = item.VariantId,
                ColorId = item.ColorId,
                Quantity = item.Quantity,
                ProductName = product.Name ?? string.Empty,
                ImageUrl = product.ImageUrl ?? string.Empty,
                UnitPrice = ResolveUnitPrice(variant?.Price, product.PriceAfterDiscount, product.Price),
                OriginalPrice = ResolveOriginalPrice(variant?.PriceBeforeDiscount, variant?.Price, variant != null, product.Price),
                Size = variant?.Size ?? string.Empty,
                Type = variant?.Type ?? string.Empty,
                Color = product.Color?.ColorName ?? item.Color ?? string.Empty,
                EnglishColor = product.Color?.EnglishColor ?? item.EnglishColor ?? string.Empty
            };

            lock (cachedCart)
            {
                var existingItem = cachedCart.Cart.Items.FirstOrDefault(i =>
                    i.ProductId == newItem.ProductId &&
                    i.VariantId == newItem.VariantId &&
                    i.ColorId == newItem.ColorId);

                if (existingItem != null)
                {
                    existingItem.Quantity += newItem.Quantity;
                }
                else
                {
                    cachedCart.Cart.Items.Add(newItem);
                }

                cachedCart.CreatedAt = DateTime.UtcNow;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error adding product {ProductId} to cart for user {UserId}.", item.ProductId, userId);
        }
    }

    public async Task<List<CartItem>> GetCartItems(string? userId, string languageCode = "en")
    {
        if (string.IsNullOrEmpty(userId) || !_carts.TryGetValue(userId, out var cached))
            return new List<CartItem>();

        List<CartItem> snapshot;
        lock (cached)
        {
            if (cached.Cart.Items.Count == 0)
                return new List<CartItem>();

            snapshot = cached.Cart.Items.ToList();
        }

        return await GetProductImageName(snapshot, languageCode);
    }

    public async Task<int> GetCartItemsCount(string? userId, string languageCode = "en")
    {
        if (string.IsNullOrEmpty(userId) || !_carts.TryGetValue(userId, out var cached))
            return 0;

        List<CartItem> snapshot;
        lock (cached)
        {
            if (cached.Cart.Items.Count == 0)
                return 0;

            snapshot = cached.Cart.Items.ToList();
        }

        return await GetProductImageNameCount(snapshot, languageCode);
    }

    public async Task<List<CartItem>> GetProductImageName(List<CartItem> items, string languageCode)
    {
        if (items == null || items.Count == 0)
            return new List<CartItem>();

        var validItems = items.Where(i => i != null && i.Quantity > 0).ToList();
        if (validItems.Count == 0)
            return new List<CartItem>();

        List<CartItem> returnList = new();

        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<WallShopContext>();

        bool isArabic = string.Equals(languageCode, "ar", StringComparison.OrdinalIgnoreCase);

        var productIds = validItems.Select(i => i.ProductId).Distinct().ToList();

        var products = await context.Products
            .Where(p => productIds.Contains(p.Id))
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.NameEN,
                p.Price,
                p.PriceAfterDiscount,
                Image = p.Images
                    .Select(i => i.RelativePath)
                    .FirstOrDefault(),
                Variants = p.Variants.Select(v => new
                {
                    v.Id,
                    v.Size,
                    v.Type,
                    v.EnglishSize,
                    v.EnglishType,
                    v.Price,
                    v.PriceBeforeDiscount
                }).ToList(),
                Colors = p.NewProductColors
                    .Where(c => c.Color != null)
                    .Select(c => new
                    {
                        c.ColorId,
                        c.Color.ColorName,
                        c.Color.EnglishColor
                    }).ToList()
            })
            .AsNoTracking()
            .ToListAsync();

        var productMap = products.ToDictionary(p => p.Id);

        foreach (var item in validItems)
        {
            if (!productMap.TryGetValue(item.ProductId, out var product))
                continue;

            var variant = product.Variants.FirstOrDefault(v => v.Id == item.VariantId);

            if (item.VariantId > 0 && variant == null)
                continue;

            bool existVariant = variant != null;
            if (existVariant && item.VariantId == 0)
                continue;

            var color = product.Colors.FirstOrDefault(c => c.ColorId == item.ColorId);

            string colorAR = color?.ColorName ?? "";
            string colorEN = color?.EnglishColor ?? "";

            var cartItem = new CartItem
            {
                ProductId = item.ProductId,
                ColorId = item.ColorId,
                VariantId = item.VariantId,
                Quantity = item.Quantity,
                ProductName = isArabic ? (product.Name ?? string.Empty) : (product.NameEN ?? string.Empty),
                Color = isArabic ? colorAR : colorEN,
                EnglishColor = colorEN,
                Size = isArabic ? variant?.Size ?? "" : variant?.EnglishSize ?? "",
                Type = isArabic ? variant?.Type ?? "" : variant?.EnglishType ?? "",
                UnitPrice = ResolveUnitPrice(variant?.Price, product.PriceAfterDiscount, product.Price),
                OriginalPrice = ResolveOriginalPrice(variant?.PriceBeforeDiscount, variant?.Price, variant != null, product.Price),
                ImageUrl = product.Image ?? string.Empty
            };

            returnList.Add(cartItem);
        }

        return returnList;
    }

    public async Task<int> GetProductImageNameCount(List<CartItem> items, string languageCode)
    {
        if (items == null || items.Count == 0)
            return 0;

        var validItems = items.Where(i => i != null && i.Quantity > 0).ToList();
        if (validItems.Count == 0)
            return 0;

        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<WallShopContext>();

        var productIds = validItems.Select(i => i.ProductId).Distinct().ToList();

        var products = await context.Products
            .Where(p => productIds.Contains(p.Id))
            .Select(p => new
            {
                p.Id,
                VariantIds = p.Variants.Select(v => v.Id).ToList()
            })
            .AsNoTracking()
            .ToListAsync();

        var productMap = products.ToDictionary(p => p.Id, p => p.VariantIds);

        HashSet<(int ProductId, int VariantId)> uniqueItems = new();

        foreach (var item in validItems)
        {
            if (!productMap.TryGetValue(item.ProductId, out var variantIds))
                continue;

            bool existVariant = variantIds.Contains(item.VariantId);

            if ((existVariant && item.VariantId == 0) || (!existVariant && item.VariantId != 0))
                continue;

            uniqueItems.Add((item.ProductId, item.VariantId));
        }

        return uniqueItems.Count;
    }

    public void CleanupExpiredCarts()
    {
        var expirationTime = DateTime.UtcNow.AddHours(-48);
        var expiredKeys = _carts
            .Where(kvp => kvp.Value.CreatedAt < expirationTime)
            .Select(kvp => kvp.Key)
            .ToList();

        foreach (var key in expiredKeys)
        {
            _carts.TryRemove(key, out _);
        }
    }

    public void ClearCart(string? userId)
    {
        if (string.IsNullOrEmpty(userId))
            return;

        _carts.TryRemove(userId, out _);
    }

    public async Task<List<CartItem>?> UpdateQuantityAsync(string? userId, int productId, int variantId, int quantity, int colorId, string languageCode)
    {
        if (string.IsNullOrEmpty(userId) || !_carts.TryGetValue(userId, out var cachedCart))
            return null;

        List<CartItem> snapshot;
        lock (cachedCart)
        {
            var itemToUpdate = cachedCart.Cart.Items.FirstOrDefault(i =>
                i.ProductId == productId &&
                i.VariantId == variantId &&
                i.ColorId == colorId);

            if (itemToUpdate == null)
                return null;

            if (quantity <= 0)
            {
                cachedCart.Cart.Items.Remove(itemToUpdate);
            }
            else
            {
                itemToUpdate.Quantity = quantity;
            }

            cachedCart.CreatedAt = DateTime.UtcNow;
            snapshot = cachedCart.Cart.Items.ToList();
        }

        return snapshot.Count == 0
            ? new List<CartItem>()
            : await GetProductImageName(snapshot, languageCode);
    }

    public async Task<List<CartItem>?> RemoveItemAsync(string? userId, int productId, int variantId, int colorId, string languageCode)
    {
        if (string.IsNullOrEmpty(userId) || !_carts.TryGetValue(userId, out var cachedCart))
            return null;

        List<CartItem> snapshot;
        lock (cachedCart)
        {
            var itemToDelete = cachedCart.Cart.Items.FirstOrDefault(i =>
                i.ProductId == productId &&
                i.VariantId == variantId &&
                i.ColorId == colorId);

            if (itemToDelete == null)
                return null;

            cachedCart.Cart.Items.Remove(itemToDelete);
            cachedCart.CreatedAt = DateTime.UtcNow;
            snapshot = cachedCart.Cart.Items.ToList();
        }

        return snapshot.Count == 0
            ? new List<CartItem>()
            : await GetProductImageName(snapshot, languageCode);
    }

    public int GetCountOfCartsForSpecificUser(string? userId)
    {
        if (string.IsNullOrEmpty(userId) || !_carts.TryGetValue(userId, out var cached))
            return 0;

        lock (cached)
        {
            return cached.Cart.Items.Count;
        }
    }
}