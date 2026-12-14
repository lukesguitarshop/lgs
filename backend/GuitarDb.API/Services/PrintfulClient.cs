using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GuitarDb.API.Services;

/// <summary>Printful answered with an error, or could not be reached at all.</summary>
public class PrintfulException : Exception
{
    /// <summary>The HTTP status Printful returned; 0 when the request never got an answer.</summary>
    public int StatusCode { get; }

    public PrintfulException(string message, int statusCode = 0, Exception? inner = null) : base(message, inner)
    {
        StatusCode = statusCode;
    }
}

/// <summary>
/// The shop's side of Printful's API (https://developers.printful.com): reading the
/// products designed there, quoting shipping, and handing over paid orders.
///
/// Needs Printful:ApiToken (a private token from Printful's developer portal). A token
/// that covers more than one Printful store also needs Printful:StoreId.
/// </summary>
public class PrintfulClient
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new LenientStringConverter() }
    };

    private readonly HttpClient _http;
    private readonly ILogger<PrintfulClient> _logger;
    private readonly string? _token;
    private readonly string? _storeId;
    private readonly string _baseUrl;

    public PrintfulClient(HttpClient http, IConfiguration configuration, ILogger<PrintfulClient> logger)
    {
        _http = http;
        _logger = logger;
        _token = configuration["Printful:ApiToken"];
        _storeId = configuration["Printful:StoreId"];
        _baseUrl = (configuration["Printful:BaseUrl"] ?? "https://api.printful.com").TrimEnd('/');
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    /// <summary>False until a Printful token is set; nothing here works without one.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_token);

    /// <summary>Every product in the Printful store, without its variants.</summary>
    public async Task<List<PrintfulProductSummary>> ListProductsAsync(CancellationToken ct = default)
    {
        const int pageSize = 100;
        var all = new List<PrintfulProductSummary>();

        for (var offset = 0; offset < 2000; offset += pageSize)
        {
            var page = await SendAsync<List<PrintfulProductSummary>>(
                HttpMethod.Get, $"/store/products?limit={pageSize}&offset={offset}", null, ct) ?? new();
            all.AddRange(page);
            if (page.Count < pageSize) break;
        }

        return all;
    }

    /// <summary>One product with every size and colour it comes in.</summary>
    public Task<PrintfulProductDetail?> GetProductAsync(long productId, CancellationToken ct = default) =>
        SendAsync<PrintfulProductDetail>(HttpMethod.Get, $"/store/products/{productId}", null, ct);

    /// <summary>What Printful would charge to ship these items to this address, per shipping method.</summary>
    public async Task<List<PrintfulShippingRate>> GetShippingRatesAsync(
        PrintfulRecipient recipient, IEnumerable<(long CatalogVariantId, int Quantity)> items, string currency,
        CancellationToken ct = default)
    {
        var body = new
        {
            recipient = new
            {
                address1 = recipient.Address1,
                city = recipient.City,
                country_code = recipient.CountryCode,
                state_code = recipient.StateCode,
                zip = recipient.Zip
            },
            items = items.Select(i => new { variant_id = i.CatalogVariantId, quantity = i.Quantity }).ToList(),
            currency
        };

        return await SendAsync<List<PrintfulShippingRate>>(HttpMethod.Post, "/shipping/rates", body, ct) ?? new();
    }

    /// <summary>
    /// Creates the order as a draft. A draft costs nothing and is not printed until it is
    /// confirmed. <paramref name="externalId"/> is the site's own order id; Printful
    /// refuses a second order with the same one, which is what stops a double hand-over.
    /// </summary>
    public Task<PrintfulOrder?> CreateDraftOrderAsync(
        string externalId, string shippingMethod, PrintfulRecipient recipient,
        IEnumerable<PrintfulOrderLine> lines, CancellationToken ct = default)
    {
        var body = new
        {
            external_id = externalId,
            shipping = shippingMethod,
            recipient,
            items = lines.Select(l => new
            {
                sync_variant_id = l.SyncVariantId,
                quantity = l.Quantity,
                retail_price = l.RetailPrice.ToString("F2", CultureInfo.InvariantCulture)
            }).ToList()
        };

        return SendAsync<PrintfulOrder>(HttpMethod.Post, "/orders", body, ct);
    }

    /// <summary>Sends a draft to production. This is the step Printful charges the shop for.</summary>
    public Task<PrintfulOrder?> ConfirmOrderAsync(long printfulOrderId, CancellationToken ct = default) =>
        SendAsync<PrintfulOrder>(HttpMethod.Post, $"/orders/{printfulOrderId}/confirm", null, ct);

    /// <summary>The order Printful holds for one of the site's order ids, or null when it has none.</summary>
    public async Task<PrintfulOrder?> GetOrderByExternalIdAsync(string externalId, CancellationToken ct = default)
    {
        try
        {
            return await SendAsync<PrintfulOrder>(HttpMethod.Get, $"/orders/@{Uri.EscapeDataString(externalId)}", null, ct);
        }
        catch (PrintfulException ex) when (ex.StatusCode == 404)
        {
            return null;
        }
    }

    /// <summary>
    /// Tells Printful where to report shipped, failed and cancelled orders. Replaces
    /// whatever address was registered before.
    /// </summary>
    public Task<JsonElement> SetWebhookAsync(string url, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "/webhooks", new
        {
            url,
            types = new[] { "package_shipped", "package_returned", "order_failed", "order_canceled", "order_put_hold", "order_remove_hold" }
        }, ct);

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            throw new PrintfulException("Printful is not connected yet: no API token is set.");
        }

        using var request = new HttpRequestMessage(method, _baseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        if (!string.IsNullOrWhiteSpace(_storeId))
        {
            request.Headers.Add("X-PF-Store-Id", _storeId);
        }
        if (body != null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        }

        HttpResponseMessage response;
        string text;
        try
        {
            response = await _http.SendAsync(request, ct);
            text = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _logger.LogError(ex, "Printful {Method} {Path} did not answer", method, path);
            throw new PrintfulException("Printful could not be reached. Try again in a few minutes.", 0, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var reason = ReadError(text) ?? $"HTTP {(int)response.StatusCode}";
                _logger.LogWarning("Printful {Method} {Path} failed ({Status}): {Reason}",
                    method, path, (int)response.StatusCode, reason);
                throw new PrintfulException(reason, (int)response.StatusCode);
            }

            try
            {
                var envelope = JsonSerializer.Deserialize<Envelope<T>>(text, Json);
                return envelope == null ? default : envelope.Result;
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Printful {Method} {Path} returned something unreadable", method, path);
                throw new PrintfulException("Printful returned a response this site could not read.", (int)response.StatusCode, ex);
            }
        }
    }

    /// <summary>Printful's own explanation from an error body: {"code":400,"result":"...","error":{"message":"..."}}.</summary>
    internal static string? ReadError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
            {
                return message.GetString();
            }

            if (root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.String)
            {
                return result.GetString();
            }
        }
        catch (JsonException)
        {
            // Not JSON (a gateway page, an empty body): the caller falls back to the status.
        }

        return null;
    }

    /// <summary>
    /// Printful sends money as text ("29.00") in most places and as a bare number in a
    /// few. Either is read as text, so one odd field cannot make a whole answer unreadable.
    /// </summary>
    private class LenientStringConverter : JsonConverter<string>
    {
        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString(),
                JsonTokenType.Number => Encoding.UTF8.GetString(reader.ValueSpan),
                JsonTokenType.True => "true",
                JsonTokenType.False => "false",
                JsonTokenType.Null => null,
                _ => SkipAndReturnNull(ref reader)
            };

        private static string? SkipAndReturnNull(ref Utf8JsonReader reader)
        {
            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value);
    }

    private class Envelope<T>
    {
        [JsonPropertyName("result")]
        public T? Result { get; set; }
    }
}

// ---- What Printful sends and receives. Only the fields the site reads are declared. ----

public class PrintfulProductSummary
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("thumbnail_url")] public string? ThumbnailUrl { get; set; }
    [JsonPropertyName("is_ignored")] public bool IsIgnored { get; set; }
}

public class PrintfulProductDetail
{
    [JsonPropertyName("sync_product")] public PrintfulProductSummary? Product { get; set; }
    [JsonPropertyName("sync_variants")] public List<PrintfulSyncVariant> Variants { get; set; } = new();
}

public class PrintfulSyncVariant
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    /// <summary>The catalogue id of the blank garment.</summary>
    [JsonPropertyName("variant_id")] public long VariantId { get; set; }
    [JsonPropertyName("retail_price")] public string? RetailPrice { get; set; }
    [JsonPropertyName("currency")] public string? Currency { get; set; }
    [JsonPropertyName("sku")] public string? Sku { get; set; }
    [JsonPropertyName("size")] public string? Size { get; set; }
    [JsonPropertyName("color")] public string? Color { get; set; }
    /// <summary>False while the variant is not fully set up in Printful and cannot be ordered.</summary>
    [JsonPropertyName("synced")] public bool Synced { get; set; } = true;
    [JsonPropertyName("is_ignored")] public bool IsIgnored { get; set; }
    [JsonPropertyName("product")] public PrintfulVariantProduct? Product { get; set; }
    [JsonPropertyName("files")] public List<PrintfulFile> Files { get; set; } = new();

    /// <summary>The mock-up of the printed garment when there is one, else the blank's own photo.</summary>
    public string? BestImage() =>
        Files.FirstOrDefault(f => f.Type == "preview" && !string.IsNullOrEmpty(f.PreviewUrl))?.PreviewUrl
        ?? Product?.Image;

    public decimal ParsedRetailPrice() =>
        decimal.TryParse(RetailPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var price) ? price : 0m;
}

public class PrintfulVariantProduct
{
    [JsonPropertyName("image")] public string? Image { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
}

public class PrintfulFile
{
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("preview_url")] public string? PreviewUrl { get; set; }
}

public class PrintfulShippingRate
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("rate")] public string? Rate { get; set; }
    [JsonPropertyName("currency")] public string? Currency { get; set; }
    [JsonPropertyName("minDeliveryDays")] public int? MinDeliveryDays { get; set; }
    [JsonPropertyName("maxDeliveryDays")] public int? MaxDeliveryDays { get; set; }

    public decimal? ParsedRate() =>
        decimal.TryParse(Rate, NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) ? rate : null;
}

public class PrintfulRecipient
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("address1")] public string Address1 { get; set; } = string.Empty;
    [JsonPropertyName("address2")] public string? Address2 { get; set; }
    [JsonPropertyName("city")] public string City { get; set; } = string.Empty;
    [JsonPropertyName("state_code")] public string? StateCode { get; set; }
    [JsonPropertyName("country_code")] public string CountryCode { get; set; } = string.Empty;
    [JsonPropertyName("zip")] public string Zip { get; set; } = string.Empty;
    [JsonPropertyName("email")] public string? Email { get; set; }
}

public record PrintfulOrderLine(long SyncVariantId, int Quantity, decimal RetailPrice);

public class PrintfulOrder
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("external_id")] public string? ExternalId { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
    [JsonPropertyName("costs")] public PrintfulCosts? Costs { get; set; }
    [JsonPropertyName("shipments")] public List<PrintfulShipment> Shipments { get; set; } = new();
}

public class PrintfulCosts
{
    [JsonPropertyName("total")] public string? Total { get; set; }

    public decimal? ParsedTotal() =>
        decimal.TryParse(Total, NumberStyles.Number, CultureInfo.InvariantCulture, out var total) ? total : null;
}

public class PrintfulShipment
{
    [JsonPropertyName("carrier")] public string? Carrier { get; set; }
    [JsonPropertyName("service")] public string? Service { get; set; }
    [JsonPropertyName("tracking_number")] public string? TrackingNumber { get; set; }
    [JsonPropertyName("tracking_url")] public string? TrackingUrl { get; set; }
}
