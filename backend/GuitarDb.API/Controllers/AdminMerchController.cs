using GuitarDb.API.Attributes;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;

namespace GuitarDb.API.Controllers;

/// <summary>
/// The shop's side of merch: pull the products in from Printful, choose which are on
/// sale, and watch (and unstick) the orders Printful is making.
/// </summary>
[ApiController]
[Route("api/admin/merch")]
[AdminAuthorize]
public class AdminMerchController : ControllerBase
{
    private readonly MongoDbService _mongoDbService;
    private readonly MerchOrderService _merchOrders;
    private readonly PrintfulClient _printful;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;

    public AdminMerchController(
        MongoDbService mongoDbService,
        MerchOrderService merchOrders,
        PrintfulClient printful,
        IConfiguration configuration,
        IWebHostEnvironment environment)
    {
        _mongoDbService = mongoDbService;
        _merchOrders = merchOrders;
        _printful = printful;
        _configuration = configuration;
        _environment = environment;
    }

    /// <summary>Connection state, every product (hidden ones included) and every merch order.</summary>
    [HttpGet]
    public async Task<IActionResult> Overview()
    {
        var products = await _mongoDbService.GetAllMerchProductsAsync();
        var orders = await _mongoDbService.GetMerchOrdersAsync();
        var buyers = (await _mongoDbService.GetUsersByIdsAsync(orders.Select(o => o.UserId)))
            .ToDictionary(u => u.Id!, u => u);

        return Ok(new
        {
            printfulConnected = _printful.IsConfigured,
            webhookSecretSet = !string.IsNullOrEmpty(_configuration["Printful:WebhookSecret"]),
            autoConfirm = _configuration.GetValue<bool?>("Printful:AutoConfirm") ?? true,
            products = products.Select(p => new
            {
                id = p.Id,
                name = p.Name,
                description = p.Description,
                image = p.ThumbnailUrl ?? p.Variants.FirstOrDefault()?.ImageUrl,
                active = p.Active,
                variantCount = p.Variants.Count,
                colors = p.Variants.Select(v => v.Color).Where(c => c.Length > 0).Distinct().ToList(),
                sizes = p.Variants.Select(v => v.Size).Where(s => s.Length > 0).Distinct().ToList(),
                priceFrom = p.Variants.Count == 0 ? 0m : p.Variants.Min(v => v.RetailPrice),
                priceTo = p.Variants.Count == 0 ? 0m : p.Variants.Max(v => v.RetailPrice),
                compareAtPrice = p.CompareAtPrice,
                currency = p.Variants.FirstOrDefault()?.Currency ?? "USD",
                syncedAt = p.SyncedAt
            }),
            orders = orders.Select(o => OrderRow(o, o.UserId != null ? buyers.GetValueOrDefault(o.UserId) : null))
        });
    }

    private static object OrderRow(Order o, User? buyer) => new
    {
        id = o.Id,
        createdAt = o.CreatedAt,
        buyerName = buyer?.FullName ?? o.BuyerName ?? o.ShippingAddress.FullName,
        buyerEmail = buyer?.Email ?? o.GuestEmail ?? "",
        items = o.Items.Select(i => new { title = i.ListingTitle, quantity = i.Quantity, price = i.Price }),
        total = o.TotalAmount,
        shipping = o.ShippingAmount,
        currency = o.Currency,
        status = o.Status,
        adminNotes = o.AdminNotes,
        trackingCarrier = o.TrackingCarrier,
        trackingNumber = o.TrackingNumber,
        printfulStatus = o.Printful?.Status ?? PrintfulStatus.NotSubmitted,
        printfulOrderId = o.Printful?.OrderId,
        printfulCost = o.Printful?.Cost,
        printfulError = o.Printful?.Error,
        trackingUrl = o.Printful?.TrackingUrl,
        profit = MerchRules.Profit(o),
        canSubmit = PrintfulStatus.CanSubmit(o.Printful?.Status ?? PrintfulStatus.NotSubmitted)
    };

    /// <summary>Copies the Printful store's products and prices here. New products arrive hidden.</summary>
    [HttpPost("sync")]
    public async Task<IActionResult> Sync(CancellationToken ct)
    {
        if (!_printful.IsConfigured)
        {
            return BadRequest(new { error = "Printful is not connected yet. Add the Printful API token to the server's secrets first." });
        }

        try
        {
            var result = await _merchOrders.SyncCatalogAsync(ct);
            return Ok(result);
        }
        catch (PrintfulException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = $"Printful said: {ex.Message}" });
        }
    }

    /// <summary>Puts a product on sale or takes it off, and edits its description and regular price.</summary>
    [HttpPatch("products/{id}")]
    public async Task<IActionResult> UpdateProduct(string id, [FromBody] UpdateMerchProductRequest request)
    {
        var product = await _mongoDbService.GetMerchProductByIdAsync(id);
        if (product == null) return NotFound(new { error = "Product not found" });

        if (request.Active == true && product.Variants.Count == 0)
        {
            return BadRequest(new { error = "This product has nothing to sell yet. Give its variants a retail price in Printful, then sync again." });
        }

        if (request.Description != null && request.Description.Length > 2000)
        {
            return BadRequest(new { error = "Keep the description under 2,000 characters." });
        }

        if (request.CompareAtPrice is < 0 or > 10000)
        {
            return BadRequest(new { error = "That regular price doesn't look right." });
        }

        if (request.CompareAtPrice > 0 && product.Variants.Count > 0
            && request.CompareAtPrice <= product.Variants.Max(v => v.RetailPrice))
        {
            return BadRequest(new { error = "The regular price has to be higher than the price it sells for now." });
        }

        await _mongoDbService.UpdateMerchProductAsync(id, request.Active, request.Description, request.CompareAtPrice);
        return Ok(new { success = true });
    }

    /// <summary>Sends (or re-sends) a paid order to Printful. Safe to press twice.</summary>
    [HttpPost("orders/{id}/submit")]
    public async Task<IActionResult> SubmitOrder(string id)
    {
        var order = await LoadMerchOrderAsync(id);
        if (order == null) return NotFound(new { error = "Order not found" });

        order = await _merchOrders.SubmitToPrintfulAsync(order);
        return order.Printful?.Status == PrintfulStatus.SubmitFailed
            ? BadRequest(new { error = order.Printful.Error ?? "Printful did not accept the order." })
            : Ok(new { success = true, printfulStatus = order.Printful?.Status });
    }

    /// <summary>Asks Printful where an order stands right now.</summary>
    [HttpPost("orders/{id}/refresh")]
    public async Task<IActionResult> RefreshOrder(string id)
    {
        var order = await LoadMerchOrderAsync(id);
        if (order == null) return NotFound(new { error = "Order not found" });

        try
        {
            order = await _merchOrders.RefreshFromPrintfulAsync(order);
            return Ok(new { success = true, printfulStatus = order.Printful?.Status, status = order.Status });
        }
        catch (PrintfulException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = $"Printful said: {ex.Message}" });
        }
    }

    /// <summary>
    /// Tells Printful to report shipped and failed orders to this server. Without it the
    /// site still finds out, by asking every half hour.
    /// </summary>
    [HttpPost("webhook")]
    public async Task<IActionResult> RegisterWebhook(CancellationToken ct)
    {
        var secret = _configuration["Printful:WebhookSecret"];
        if (string.IsNullOrEmpty(secret))
        {
            return BadRequest(new { error = "Set a Printful webhook secret in the server's secrets first." });
        }

        // The API's own public address. Behind Fly's proxy the request arrives as plain
        // http, and Printful must be given the https address.
        var baseUrl = (_configuration["Printful:WebhookBaseUrl"]
            ?? $"{(_environment.IsDevelopment() ? Request.Scheme : "https")}://{Request.Host}").TrimEnd('/');
        var url = $"{baseUrl}/api/merch/printful/webhook?key={Uri.EscapeDataString(secret)}";

        try
        {
            await _printful.SetWebhookAsync(url, ct);
            return Ok(new { success = true });
        }
        catch (PrintfulException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = $"Printful said: {ex.Message}" });
        }
    }

    private async Task<Order?> LoadMerchOrderAsync(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return null;
        var order = await _mongoDbService.GetOrderByIdAsync(id);
        return order?.OrderType == OrderType.Merch ? order : null;
    }

    public class UpdateMerchProductRequest
    {
        public bool? Active { get; set; }
        public string? Description { get; set; }
        /// <summary>The usual price to show struck through. 0 removes it.</summary>
        public decimal? CompareAtPrice { get; set; }
    }
}
