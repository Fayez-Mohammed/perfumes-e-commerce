using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace WallsShop.Services;

public class PaymobSettings
{
    public string BaseUrl { get; set; } = "https://accept.paymob.com";
    public string SecretKey { get; set; } = string.Empty;
    public string PublicKey { get; set; } = string.Empty;
    public string HmacSecret { get; set; } = string.Empty;

    /// <summary>Integration ID بتاع الكارت (Online Card).</summary>
    public int CardIntegrationId { get; set; }

    /// <summary>Integration ID بتاع المحفظة (Mobile Wallet - فودافون كاش). 0 = مقفول.</summary>
    public int WalletIntegrationId { get; set; }

    public string Currency { get; set; } = "EGP";

    /// <summary>رابط الـ API العام HTTPS (بدون / في الآخر). بيتبني منه notification_url.</summary>
    public string PublicApiUrl { get; set; } = string.Empty;

    /// <summary>رابط صفحة النتيجة في الفرونت. {orderId} بيتستبدل برقم الأوردر.</summary>
    public string RedirectionUrlTemplate { get; set; } = "https://mariam-perfume.runasp.net/payment-result/{orderId}";
}

public static class PaymobMoney
{
    /// <summary>جنيه → قرش. بتتساوى مع اللي Paymob مستنيه في amount.</summary>
    public static long ToCents(decimal amount) =>
        (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);
}

public record PaymobItem(string Name, long UnitAmountCents, int Quantity);

public record PaymobBilling(string FirstName, string LastName, string Email, string Phone, string Street);

public record PaymobIntentionRequest(
    long AmountCents,
    int IntegrationId,
    string Reference,
    int OrderId,
    IReadOnlyList<PaymobItem> Items,
    PaymobBilling Billing);

public record PaymobIntentionResult(string ClientSecret, long? IntentionOrderId, string CheckoutUrl);

public class PaymobException : Exception
{
    public PaymobException(string message, Exception? inner = null) : base(message, inner) { }
}

public interface IPaymobService
{
    Task<PaymobIntentionResult> CreateIntentionAsync(PaymobIntentionRequest request, CancellationToken ct = default);
}

public class PaymobService : IPaymobService
{
    private readonly HttpClient _http;
    private readonly PaymobSettings _settings;
    private readonly ILogger<PaymobService> _logger;

    public PaymobService(HttpClient http, IOptions<PaymobSettings> settings, ILogger<PaymobService> logger)
    {
        _http = http;
        _settings = settings.Value;
        _logger = logger;
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    public async Task<PaymobIntentionResult> CreateIntentionAsync(PaymobIntentionRequest r, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.SecretKey) || string.IsNullOrWhiteSpace(_settings.PublicKey))
        {
            _logger.LogError(
                "Paymob configuration missing keys for order {OrderId} (IntegrationId {IntegrationId}). HasSecretKey={HasSecretKey}, HasPublicKey={HasPublicKey}",
                r.OrderId, r.IntegrationId, !string.IsNullOrWhiteSpace(_settings.SecretKey), !string.IsNullOrWhiteSpace(_settings.PublicKey));
            throw new PaymobException("Paymob keys are not configured (Paymob:SecretKey / Paymob:PublicKey).");
        }

        if (!_settings.PublicApiUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogError(
                "Paymob:PublicApiUrl is invalid ({PublicApiUrl}) for order {OrderId}",
                _settings.PublicApiUrl, r.OrderId);
            throw new PaymobException("Paymob:PublicApiUrl must be a public HTTPS url (used for the webhook).");
        }

        // Paymob بتتحقق إن مجموع (سعر الصنف × الكمية) = amount
        var itemsTotal = r.Items.Sum(i => i.UnitAmountCents * i.Quantity);
        if (itemsTotal != r.AmountCents)
        {
            _logger.LogError(
                "Paymob items total mismatch for order {OrderId}: ItemsTotal={ItemsTotal}, AmountCents={AmountCents}",
                r.OrderId, itemsTotal, r.AmountCents);
            throw new PaymobException($"Items total ({itemsTotal}) does not match amount ({r.AmountCents}).");
        }

        var baseUrl = string.IsNullOrWhiteSpace(_settings.BaseUrl)
            ? "https://accept.paymob.com"
            : _settings.BaseUrl.TrimEnd('/');
        var redirectionTemplate = string.IsNullOrWhiteSpace(_settings.RedirectionUrlTemplate)
            ? "https://mariam-perfume.runasp.net/payment-result/{orderId}"
            : _settings.RedirectionUrlTemplate;

        var keyMode = GetKeyMode(_settings.SecretKey);
        var endpointUrl = $"{baseUrl}/v1/intention/";
        var notificationUrl = $"{_settings.PublicApiUrl.TrimEnd('/')}/api/Payments/paymob-webhook";
        var redirectionUrl = redirectionTemplate.Replace("{orderId}", r.OrderId.ToString(CultureInfo.InvariantCulture));

        _logger.LogInformation(
            "Creating Paymob intention for order {OrderId}: Reference={Reference}, IntegrationId={IntegrationId}, AmountCents={AmountCents}, Currency={Currency}, KeyMode={KeyMode}, ItemsCount={ItemsCount}, Endpoint={Endpoint}",
            r.OrderId, r.Reference, r.IntegrationId, r.AmountCents, _settings.Currency, keyMode, r.Items.Count, endpointUrl);

        var payload = new
        {
            amount = r.AmountCents,
            currency = _settings.Currency,
            payment_methods = new[] { r.IntegrationId },
            items = r.Items.Select(i => new
            {
                name = Truncate(i.Name, 50),
                amount = i.UnitAmountCents,
                description = Truncate(i.Name, 50),
                quantity = i.Quantity
            }).ToArray(),
            billing_data = new
            {
                first_name = OrNa(r.Billing.FirstName),
                last_name = OrNa(r.Billing.LastName),
                email = OrNa(r.Billing.Email),
                phone_number = OrNa(r.Billing.Phone),
                street = OrNa(r.Billing.Street),
                country = "EG",
                city = "NA",
                state = "NA",
                apartment = "NA",
                floor = "NA",
                building = "NA",
                postal_code = "NA",
                shipping_method = "NA"
            },
            special_reference = r.Reference,
            notification_url = notificationUrl,
            redirection_url = redirectionUrl
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, endpointUrl)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Token", _settings.SecretKey);

        System.Net.HttpStatusCode statusCode;
        string body;
        try
        {
            using var response = await _http.SendAsync(message, ct);
            statusCode = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogError(
                ex,
                "Failed to reach Paymob at {Endpoint} for order {OrderId} (IntegrationId={IntegrationId}, KeyMode={KeyMode})",
                endpointUrl, r.OrderId, r.IntegrationId, keyMode);
            throw new PaymobException("Could not reach Paymob.", ex);
        }

        if ((int)statusCode < 200 || (int)statusCode >= 300)
        {
            _logger.LogError(
                "Paymob intention rejected for order {OrderId}: StatusCode={StatusCode}, IntegrationId={IntegrationId}, KeyMode={KeyMode}, AmountCents={AmountCents}, Currency={Currency}, ResponseBody={ResponseBody}",
                r.OrderId, (int)statusCode, r.IntegrationId, keyMode, r.AmountCents, _settings.Currency, body);

            if ((int)statusCode == 404 && body.Contains("Integration ID", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "Paymob 404 hint for order {OrderId}: IntegrationId {IntegrationId} does not exist or does not match KeyMode={KeyMode} in Paymob Dashboard -> Developers -> Payment Integrations.",
                    r.OrderId, r.IntegrationId, keyMode);
            }

            throw new PaymobException($"Paymob returned {(int)statusCode}: {body}");
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var clientSecret = root.GetProperty("client_secret").GetString();
            if (string.IsNullOrWhiteSpace(clientSecret))
                throw new PaymobException("Paymob response has no client_secret.");

            long? intentionOrderId = null;
            if (root.TryGetProperty("intention_order_id", out var oid) && oid.ValueKind == JsonValueKind.Number)
                intentionOrderId = oid.GetInt64();

            var url = $"{baseUrl}/unifiedcheckout/" +
                      $"?publicKey={Uri.EscapeDataString(_settings.PublicKey)}" +
                      $"&clientSecret={Uri.EscapeDataString(clientSecret)}";

            _logger.LogInformation(
                "Paymob intention created for order {OrderId}: IntegrationId={IntegrationId}, PaymobOrderId={PaymobOrderId}",
                r.OrderId, r.IntegrationId, intentionOrderId);

            return new PaymobIntentionResult(clientSecret, intentionOrderId, url);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            _logger.LogError(
                ex,
                "Unexpected Paymob intention response for order {OrderId} (IntegrationId={IntegrationId}): {ResponseBody}",
                r.OrderId, r.IntegrationId, body);
            throw new PaymobException($"Unexpected Paymob response: {body}", ex);
        }
    }

    private static string GetKeyMode(string secretKey) =>
        secretKey.Contains("_test_", StringComparison.OrdinalIgnoreCase) ? "Test"
        : secretKey.Contains("_live_", StringComparison.OrdinalIgnoreCase) ? "Live"
        : "Unknown";

    private static string OrNa(string? v) => string.IsNullOrWhiteSpace(v) ? "NA" : v.Trim();

    private static string Truncate(string? v, int max)
    {
        var s = string.IsNullOrWhiteSpace(v) ? "Item" : v.Trim();
        return s.Length <= max ? s : s[..max];
    }
}
