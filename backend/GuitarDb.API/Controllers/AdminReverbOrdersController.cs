using GuitarDb.API.Attributes;
using GuitarDb.API.Models.Reverb;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace GuitarDb.API.Controllers;

/// <summary>The shop's Reverb sales, read live from Reverb and shown beside the website's orders.</summary>
[ApiController]
[Route("api/admin/reverb-orders")]
[AdminAuthorize]
public class AdminReverbOrdersController : ControllerBase
{
    private const int PageSize = 25;

    private readonly ReverbOrdersClient _client;
    private readonly ReverbSalesService _sales;
    private readonly ILogger<AdminReverbOrdersController> _logger;

    public AdminReverbOrdersController(ReverbOrdersClient client, ReverbSalesService sales, ILogger<AdminReverbOrdersController> logger)
    {
        _client = client;
        _sales = sales;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> GetOrders([FromQuery] bool toShip = false, [FromQuery] int page = 1, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _client.GetOrdersAsync(toShip, Math.Max(1, page), PageSize, cancellationToken: cancellationToken);
            var orders = result.Orders ?? new List<ReverbOrder>();
            var transactions = await _sales.ApplyAsync(orders);

            return Ok(new
            {
                total = result.Total,
                page = result.CurrentPage,
                totalPages = result.TotalPages,
                orders = orders.OrderByDescending(o => o.CreatedAt).Select(o =>
                {
                    var txn = transactions.GetValueOrDefault(o.OrderNumber);
                    var address = o.ShippingAddress;
                    return new
                    {
                        orderNumber = o.OrderNumber,
                        title = o.Title ?? "",
                        quantity = o.Quantity ?? 1,
                        status = o.Status,
                        createdAt = o.CreatedAt.UtcDateTime,
                        buyerName = o.BuyerName ?? address?.Name ?? "",
                        price = o.AmountProduct?.Value,
                        total = o.Total?.Value,
                        payout = o.Payout?.Value,
                        currency = o.Total?.Currency ?? "USD",
                        payoutCurrency = o.Payout?.Currency ?? "USD",
                        localPickup = o.LocalPickup ?? false,
                        trackingCarrier = o.ShippingProvider,
                        trackingNumber = o.ShippingCode,
                        url = ReverbUrl(o.Links?.Web?.Href),
                        transactionId = txn?.Id,
                        shippingAddress = address == null ? null : new
                        {
                            fullName = address.Name ?? o.BuyerName ?? "",
                            line1 = address.StreetAddress ?? "",
                            line2 = address.ExtendedAddress,
                            city = address.Locality ?? "",
                            state = address.Region ?? "",
                            postalCode = address.PostalCode ?? "",
                            country = address.CountryCode ?? "",
                            phone = address.Phone
                        }
                    };
                })
            });
        }
        catch (ReverbOrdersException ex)
        {
            return StatusCode(502, new { error = ex.Message });
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Failed to load Reverb orders");
            return StatusCode(502, new { error = "Couldn't load orders from Reverb" });
        }
    }

    [HttpPost("{orderNumber}/tracking")]
    public async Task<IActionResult> AddTracking(string orderNumber, [FromBody] AdminController.UpdateOrderTrackingRequest request)
    {
        var carrier = request.TrackingCarrier?.Trim();
        var number = request.TrackingNumber?.Trim();
        if (string.IsNullOrEmpty(carrier) || string.IsNullOrEmpty(number))
            return BadRequest(new { error = "Pick a carrier and enter the tracking number" });

        if (!_sales.Enabled) return Conflict(new { error = "Reverb orders are read-only on this site" });

        try
        {
            // Not tied to the request: once sent, Reverb has emailed the buyer.
            await _client.ShipAsync(orderNumber, carrier, number, CancellationToken.None);
            return Ok(new { success = true });
        }
        catch (ReverbOrdersException ex)
        {
            return StatusCode(502, new { error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add tracking to Reverb order {OrderNumber}", orderNumber);
            return StatusCode(502, new { error = "Couldn't reach Reverb - check the order before trying again" });
        }
    }

    private static string? ReverbUrl(string? href) =>
        href != null && href.StartsWith("https://reverb.com/", StringComparison.OrdinalIgnoreCase) ? href : null;
}
