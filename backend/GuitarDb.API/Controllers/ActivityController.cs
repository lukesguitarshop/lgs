using GuitarDb.API.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;

namespace GuitarDb.API.Controllers;

[ApiController]
[Route("api/activity")]
[Authorize]
public class ActivityController : ControllerBase
{
    private readonly MongoDbService _mongoDbService;
    private readonly ILogger<ActivityController> _logger;

    public ActivityController(MongoDbService mongoDbService, ILogger<ActivityController> logger)
    {
        _mongoDbService = mongoDbService;
        _logger = logger;
    }

    /// <summary>
    /// Record a client-side activity event for the current user.
    /// Used for cart and checkout-page events, since the cart lives in localStorage.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> LogActivity([FromBody] LogActivityRequest request)
    {
        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userId)) return Unauthorized(new { error = "Invalid token" });

        var listingTitle = string.IsNullOrWhiteSpace(request.ListingTitle)
            ? "an item"
            : request.ListingTitle.Trim();
        if (listingTitle.Length > 120) listingTitle = listingTitle[..120];

        // Only allow client-originated event types we expect, to avoid log spam/abuse.
        // The wording is built here, never taken from the client.
        switch (request.Type)
        {
            case "add_to_cart":
                await _mongoDbService.LogActivityAsync(
                    userId, "add_to_cart", $"Added {listingTitle} to cart", request.ListingId);
                break;

            case "remove_from_cart":
                await _mongoDbService.LogActivityAsync(
                    userId, "remove_from_cart", $"Removed {listingTitle} from cart", request.ListingId);
                break;

            case "checkout_started":
                // The checkout page reports this on every visit; once a day per cart.
                await _mongoDbService.LogActivityOncePerDayAsync(
                    userId, "checkout_started", $"Started checkout with {listingTitle}", request.ListingId);
                break;

            default:
                return BadRequest(new { error = "Unsupported activity type" });
        }

        return Ok(new { message = "logged" });
    }
}

public class LogActivityRequest
{
    public string Type { get; set; } = string.Empty;
    public string? ListingId { get; set; }
    public string? ListingTitle { get; set; }
}
