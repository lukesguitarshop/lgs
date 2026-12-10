using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace GuitarDb.API.Controllers;

/// <summary>
/// Counts arrivals at the site by where they came from (TikTok, Instagram, a search,
/// nowhere in particular), for the admin Analytics page.
/// </summary>
[ApiController]
[Route("api/visits")]
public class VisitsController : ControllerBase
{
    private readonly MongoDbService _mongoDbService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<VisitsController> _logger;

    public VisitsController(
        MongoDbService mongoDbService,
        IConfiguration configuration,
        ILogger<VisitsController> logger)
    {
        _mongoDbService = mongoDbService;
        _configuration = configuration;
        _logger = logger;
    }

    public class VisitRequest
    {
        /// <summary>The value of ?from=, utm_source or ref on the landing address.</summary>
        public string? Tag { get; set; }

        /// <summary>The browser's document.referrer.</summary>
        public string? Referrer { get; set; }

        /// <summary>The name of a click id parameter on the landing address, e.g. "fbclid".</summary>
        public string? ClickId { get; set; }
    }

    /// <summary>
    /// Called by the site once per browser session, when a visitor first lands. Counts
    /// one visit per visitor per source per day; crawlers and the shop's own admins are
    /// left out. Always answers 204 so the page learns nothing about whether it counted.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting("public-write")]
    public async Task<IActionResult> RecordVisit([FromBody] VisitRequest? request)
    {
        try
        {
            var userAgent = Request.Headers.UserAgent.ToString();
            if (ListingViewRules.IsBot(userAgent)) return NoContent();
            if (User.FindFirst("is_admin")?.Value == "true") return NoContent();

            var siteHost = Uri.TryCreate(_configuration["FrontendUrl"], UriKind.Absolute, out var site)
                ? site.Host
                : "lukesguitarshop.com";
            var source = TrafficSources.Classify(request?.Tag, request?.Referrer, request?.ClickId, siteHost);

            var ip = ListingViewRules.ClientIp(
                Request.Headers["Fly-Client-IP"].ToString(),
                Request.Headers["X-Forwarded-For"].ToString(),
                HttpContext.Connection.RemoteIpAddress?.ToString());
            var salt = _configuration["ListingViews:Salt"] ?? _configuration["Jwt:SecretKey"] ?? "listing-views";

            await _mongoDbService.RecordSiteVisitAsync(
                source, ListingViewRules.VisitorKey(ip, userAgent, salt, DateTime.UtcNow));
        }
        catch (Exception ex)
        {
            // Visit counting must never surface as an error on the site.
            _logger.LogWarning(ex, "Failed to record a site visit");
        }

        return NoContent();
    }
}
