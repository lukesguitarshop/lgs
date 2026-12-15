using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GuitarDb.API.DTOs;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MongoDB.Bson;

namespace GuitarDb.API.Controllers;

/// <summary>
/// The shopper's side of merch: the catalogue, and a checkout of its own. Merch is paid
/// for through Stripe like a guitar, then printed and shipped by Printful. The order is
/// recorded by MerchOrderService from the ordinary /checkout/complete and Stripe webhook
/// paths, which recognise a merch session by its order_type.
/// </summary>
[ApiController]
[Route("api/merch")]
public class MerchController : ControllerBase
{
    private readonly MongoDbService _mongoDbService;
    private readonly MerchOrderService _merchOrders;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<MerchController> _logger;

    public MerchController(
        MongoDbService mongoDbService,
        MerchOrderService merchOrders,
        IConfiguration configuration,
        IWebHostEnvironment environment,
        ILogger<MerchController> logger)
    {
        _mongoDbService = mongoDbService;
        _merchOrders = merchOrders;
        _configuration = configuration;
        _environment = environment;
        _logger = logger;
    }

    /// <summary>Everything on sale.</summary>
    [HttpGet]
    public async Task<IActionResult> GetProducts()
    {
        var products = await _mongoDbService.GetActiveMerchProductsAsync();
        return Ok(products.Where(p => p.Variants.Count > 0).Select(MerchProductDto.From));
    }

    /// <summary>One product on sale, with its sizes and colours.</summary>
    [HttpGet("{id}")]
    public async Task<IActionResult> GetProduct(string id)
    {
        var product = await _mongoDbService.GetMerchProductByIdAsync(id);
        if (product == null || !product.Active || product.Variants.Count == 0)
        {
            return NotFound(new { error = "That item isn't available." });
        }

        return Ok(MerchProductDto.From(product));
    }

    /// <summary>
    /// What the cart costs delivered to an address, before any payment is started. The
    /// same figures are worked out again when the payment is created.
    /// </summary>
    [HttpPost("checkout/quote")]
    [Authorize]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> Quote([FromBody] MerchCheckoutRequest request)
    {
        var (lines, quote, error) = await PriceAndQuoteAsync(request);
        if (error != null) return BadRequest(new { error });

        return Ok(MerchQuoteDto.From(lines, quote!));
    }

    /// <summary>Starts the Stripe payment for a merch cart.</summary>
    [HttpPost("checkout")]
    [Authorize]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> Checkout([FromBody] MerchCheckoutRequest request)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized(new { error = "Invalid token" });

        var (lines, quote, error) = await PriceAndQuoteAsync(request);
        if (error != null) return BadRequest(new { error });

        var user = await _mongoDbService.GetUserByIdAsync(userId);
        var session = await _merchOrders.CreateSessionAsync(
            lines, quote!, ToOrderAddress(request.ShippingAddress!), userId, user?.Email);

        return Ok(new CheckoutResponse { SessionUrl = session.Url, SessionId = session.Id });
    }

    private async Task<(List<MerchLine> Lines, MerchQuote? Quote, string? Error)> PriceAndQuoteAsync(
        MerchCheckoutRequest request)
    {
        var shipping = request.ShippingAddress;
        if (shipping == null
            || string.IsNullOrWhiteSpace(shipping.FullName)
            || string.IsNullOrWhiteSpace(shipping.Line1)
            || string.IsNullOrWhiteSpace(shipping.City)
            || string.IsNullOrWhiteSpace(shipping.PostalCode)
            || string.IsNullOrWhiteSpace(shipping.Country))
        {
            return (new(), null, "Please add a full shipping address.");
        }

        var (lines, cartError) = await _merchOrders.PriceCartAsync(
            (request.Items ?? new()).Select(i => (i.VariantId, i.Quantity)));
        if (cartError != null) return (lines, null, cartError);

        var (quote, quoteError) = await _merchOrders.QuoteAsync(lines, ToOrderAddress(shipping));
        return (lines, quote, quoteError);
    }

    private static OrderShippingAddress ToOrderAddress(ShippingAddress a) => new()
    {
        FullName = a.FullName.Trim(),
        Line1 = a.Line1.Trim(),
        Line2 = string.IsNullOrWhiteSpace(a.Line2) ? null : a.Line2.Trim(),
        City = a.City.Trim(),
        State = (a.State ?? "").Trim(),
        PostalCode = a.PostalCode.Trim(),
        Country = a.Country.Trim()
    };

    /// <summary>
    /// Printful calls this when an order ships, fails or is cancelled. The message itself
    /// is only a nudge: nothing in it is believed. The order it names is looked up again
    /// at Printful, so a forged call can at worst cause a harmless re-check.
    /// </summary>
    [HttpPost("printful/webhook")]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> PrintfulWebhook([FromQuery] string? key)
    {
        var secret = _configuration["Printful:WebhookSecret"];
        if (string.IsNullOrEmpty(secret))
        {
            if (!_environment.IsDevelopment())
            {
                _logger.LogError("Printful webhook secret is not configured; refusing the webhook");
                return StatusCode(StatusCodes.Status500InternalServerError);
            }
        }
        else if (!CryptographicOperations.FixedTimeEquals(
                     Encoding.UTF8.GetBytes(key ?? ""), Encoding.UTF8.GetBytes(secret)))
        {
            return Unauthorized();
        }

        string? externalId = null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(Request.Body);
            if (doc.RootElement.TryGetProperty("data", out var data)
                && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("order", out var orderElement)
                && orderElement.ValueKind == JsonValueKind.Object
                && orderElement.TryGetProperty("external_id", out var idElement)
                && idElement.ValueKind == JsonValueKind.String)
            {
                externalId = idElement.GetString();
            }
        }
        catch (JsonException)
        {
            return BadRequest();
        }

        // Always 200 from here on: an order this site does not know is not Printful's
        // problem, and anything else makes it retry for days.
        if (string.IsNullOrEmpty(externalId) || !ObjectId.TryParse(externalId, out _)) return Ok();

        var order = await _mongoDbService.GetOrderByIdAsync(externalId);
        if (order == null || order.OrderType != OrderType.Merch) return Ok();

        try
        {
            await _merchOrders.RefreshFromPrintfulAsync(order);
        }
        catch (PrintfulException ex)
        {
            // The half-hourly check will pick it up.
            _logger.LogWarning("Printful webhook for order {OrderId}: refresh failed: {Reason}", order.Id, ex.Message);
        }

        return Ok();
    }
}

public class MerchCheckoutRequest
{
    public List<MerchCartItemRequest>? Items { get; set; }
    public ShippingAddress? ShippingAddress { get; set; }
}

public class MerchCartItemRequest
{
    /// <summary>The Printful variant id, as listed on the product.</summary>
    public long VariantId { get; set; }
    public int Quantity { get; set; } = 1;
}

public class MerchProductDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Image { get; set; }
    public decimal PriceFrom { get; set; }
    public decimal PriceTo { get; set; }
    /// <summary>The usual price, when the shop has set one above the current price.</summary>
    public decimal? CompareAtPrice { get; set; }
    public string Currency { get; set; } = "USD";
    public List<MerchVariantDto> Variants { get; set; } = new();

    public static MerchProductDto From(MerchProduct p) => new()
    {
        Id = p.Id!,
        Name = p.Name,
        Description = p.Description,
        Image = p.ThumbnailUrl ?? p.Variants.FirstOrDefault()?.ImageUrl,
        PriceFrom = p.Variants.Count == 0 ? 0m : p.Variants.Min(v => v.RetailPrice),
        PriceTo = p.Variants.Count == 0 ? 0m : p.Variants.Max(v => v.RetailPrice),
        CompareAtPrice = MerchRules.CompareAtPrice(p),
        Currency = p.Variants.FirstOrDefault()?.Currency ?? "USD",
        Variants = p.Variants.Select(v => new MerchVariantDto
        {
            Id = v.PrintfulSyncVariantId,
            Size = v.Size,
            Color = v.Color,
            Price = v.RetailPrice,
            Currency = v.Currency,
            Image = v.ImageUrl
        }).ToList()
    };
}

public class MerchVariantDto
{
    public long Id { get; set; }
    public string Size { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string Currency { get; set; } = "USD";
    public string? Image { get; set; }
}

public class MerchQuoteDto
{
    public List<MerchQuoteLineDto> Lines { get; set; } = new();
    public decimal Subtotal { get; set; }
    public decimal Shipping { get; set; }
    public string ShippingName { get; set; } = string.Empty;
    public int? MinDeliveryDays { get; set; }
    public int? MaxDeliveryDays { get; set; }
    public decimal Total { get; set; }
    public string Currency { get; set; } = "USD";

    public static MerchQuoteDto From(List<MerchLine> lines, MerchQuote quote) => new()
    {
        Lines = lines.Select(l => new MerchQuoteLineDto
        {
            VariantId = l.SyncVariantId,
            Title = l.Title,
            UnitPrice = l.UnitPrice,
            Quantity = l.Quantity,
            LineTotal = l.LineTotal
        }).ToList(),
        Subtotal = quote.Subtotal,
        Shipping = quote.Shipping,
        ShippingName = quote.ShippingName,
        MinDeliveryDays = quote.MinDeliveryDays,
        MaxDeliveryDays = quote.MaxDeliveryDays,
        Total = quote.Total,
        Currency = quote.Currency
    };
}

public class MerchQuoteLineDto
{
    public long VariantId { get; set; }
    public string Title { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public int Quantity { get; set; }
    public decimal LineTotal { get; set; }
}
