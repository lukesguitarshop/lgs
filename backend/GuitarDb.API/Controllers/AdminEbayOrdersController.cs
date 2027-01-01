using GuitarDb.API.Attributes;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace GuitarDb.API.Controllers;

/// <summary>The shop's eBay orders, from eBay's sale emails and the Orders reports the owner drops in.</summary>
[ApiController]
[Route("api/admin/ebay-orders")]
[AdminAuthorize]
public class AdminEbayOrdersController : ControllerBase
{
    private const int MaxOrders = 5000;

    private readonly EbayOrderService _orders;

    public AdminEbayOrdersController(EbayOrderService orders)
    {
        _orders = orders;
    }

    [HttpGet]
    public async Task<IActionResult> GetOrders() => Ok(await _orders.GetOrdersAsync());

    public record ImportRequest(List<EbayOrderRow>? Orders);

    [HttpPost("import")]
    [RequestSizeLimit(5_000_000)]
    public async Task<IActionResult> Import([FromBody] ImportRequest request)
    {
        if (request.Orders is not { Count: > 0 } orders) return BadRequest(new { error = "There are no orders to add" });
        if (orders.Count > MaxOrders) return BadRequest(new { error = $"That is more than {MaxOrders} orders. Download a shorter time from eBay." });

        var (added, updated, skipped) = await _orders.ImportAsync(orders);
        return Ok(new { added, updated, skipped });
    }
}
