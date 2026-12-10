using GuitarDb.API.Attributes;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace GuitarDb.API.Controllers;

/// <summary>
/// Numbers for the admin Analytics page. One endpoint per subject, so a new kind of
/// analytics is a new action here and a new section on the page.
/// </summary>
[ApiController]
[Route("api/admin/analytics")]
[AdminAuthorize]
public class AdminAnalyticsController : ControllerBase
{
    private const int TopListingCount = 10;
    private const int RecentVisitCount = 50;

    private readonly MongoDbService _mongoDbService;

    public AdminAnalyticsController(MongoDbService mongoDbService)
    {
        _mongoDbService = mongoDbService;
    }

    /// <summary>
    /// Listing page views over the last <paramref name="days"/> days (UTC): headline
    /// totals, a day-by-day series, and the most viewed guitars in that range.
    /// </summary>
    [HttpGet("views")]
    public async Task<IActionResult> GetViews([FromQuery] int days = ViewAnalytics.DefaultDays)
    {
        days = ViewAnalytics.ClampDays(days);
        var now = DateTime.UtcNow;

        // The 7-day tile needs a week of rows even when the page asks for fewer days.
        var rows = await _mongoDbService.GetListingViewDaysAsync(
            ViewAnalytics.RangeStart(now, Math.Max(days, 7)));
        var summary = ViewAnalytics.Summarize(rows, now, days);
        var last7Days = days >= 7 ? summary.Last7Days : ViewAnalytics.Summarize(rows, now, 7).InRange;

        var allTime = await _mongoDbService.GetListingViewCountsAsync();
        var watchers = await _mongoDbService.GetWatcherCountsAsync();

        var top = summary.ByListing.Take(TopListingCount).ToList();
        var listings = top.Count > 0
            ? (await _mongoDbService.GetListingsByIdsAsync(top.Select(t => t.ListingId)))
                .ToDictionary(l => l.Id!, l => l)
            : new Dictionary<string, Models.MyListing>();

        return Ok(new
        {
            days,
            totals = new
            {
                today = summary.Today,
                last_7_days = last7Days,
                in_range = summary.InRange,
                all_time = allTime.Values.Sum(),
                listings_viewed = summary.ByListing.Count
            },
            daily = summary.Daily.Select(d => new { date = d.Date, views = d.Views }),
            top_listings = top
                // A listing deleted since it was viewed has no title to show.
                .Where(t => listings.ContainsKey(t.ListingId))
                .Select(t =>
                {
                    var listing = listings[t.ListingId];
                    return new
                    {
                        id = listing.Id,
                        listing_title = listing.ListingTitle,
                        image = listing.Images.FirstOrDefault(),
                        price = listing.Price,
                        disabled = listing.Disabled,
                        views = t.Views,
                        all_time_views = allTime.GetValueOrDefault(t.ListingId),
                        watchers = watchers.GetValueOrDefault(t.ListingId)
                    };
                })
        });
    }

    /// <summary>
    /// Where visitors arrived from over the last <paramref name="days"/> days (UTC):
    /// one row per source, most visits first, with the accounts created and orders
    /// placed by people who came from it.
    /// </summary>
    [HttpGet("sources")]
    public async Task<IActionResult> GetSources([FromQuery] int days = ViewAnalytics.DefaultDays)
    {
        days = ViewAnalytics.ClampDays(days);
        var now = DateTime.UtcNow;
        var from = TrafficSources.RangeStartUtc(now, days);

        var rows = await _mongoDbService.GetSiteVisitDaysAsync(ViewAnalytics.RangeStart(now, days));
        var summary = TrafficSources.Summarize(rows, now, days);

        var accounts = (await _mongoDbService.GetUsersWithSignupSourceAsync(from))
            .GroupBy(u => u.SignupSource!)
            .ToDictionary(g => g.Key, g => g.Count());
        var orders = (await _mongoDbService.GetOrdersWithSourceAsync(from))
            .GroupBy(o => o.TrafficSource!)
            .ToDictionary(g => g.Key, g => new { Count = g.Count(), Revenue = g.Sum(o => o.TotalAmount) });

        return Ok(new
        {
            days,
            total = summary.Total,
            today = summary.Today,
            sources = summary.BySource.Select(s => new
            {
                source = s.Source,
                visits = s.Visits,
                accounts = accounts.GetValueOrDefault(s.Source),
                orders = orders.GetValueOrDefault(s.Source)?.Count ?? 0,
                revenue = orders.GetValueOrDefault(s.Source)?.Revenue ?? 0m
            })
        });
    }

    /// <summary>
    /// One source in detail: its visits day by day, its most recent arrivals (with the
    /// account, once the visitor has one), the accounts created from it and the orders
    /// its visitors placed.
    /// </summary>
    [HttpGet("sources/{source}")]
    public async Task<IActionResult> GetSource(string source, [FromQuery] int days = ViewAnalytics.DefaultDays)
    {
        if (!TrafficSources.IsSourceKey(source)) return NotFound();

        days = ViewAnalytics.ClampDays(days);
        var now = DateTime.UtcNow;
        var from = TrafficSources.RangeStartUtc(now, days);

        var rows = (await _mongoDbService.GetSiteVisitDaysAsync(ViewAnalytics.RangeStart(now, days)))
            .Where(r => r.Source == source)
            // The day-by-day sum only needs a day and a count; reuse the listing view maths.
            .Select(r => new Models.ListingViewDay { ListingId = source, Day = r.Day, Count = r.Count });
        var daily = ViewAnalytics.Summarize(rows, now, days).Daily;

        var touches = await _mongoDbService.GetSiteVisitTouchesAsync(source, from, RecentVisitCount);
        var accounts = (await _mongoDbService.GetUsersWithSignupSourceAsync(from))
            .Where(u => u.SignupSource == source)
            .ToList();
        var orders = (await _mongoDbService.GetOrdersWithSourceAsync(from))
            .Where(o => o.TrafficSource == source)
            .ToList();

        var people = (await _mongoDbService.GetUsersByIdsAsync(
                touches.Select(t => t.UserId).Concat(orders.Select(o => o.UserId))))
            .ToDictionary(u => u.Id!, u => u);
        object? Person(string? userId) =>
            userId != null && people.TryGetValue(userId, out var user)
                ? new { id = user.Id, full_name = user.FullName, email = user.Email }
                : null;

        return Ok(new
        {
            source,
            days,
            daily = daily.Select(d => new { date = d.Date, visits = d.Views }),
            recent_visits = touches.Select(t => new { at = t.CreatedAt, user = Person(t.UserId) }),
            accounts = accounts.Select(u => new
            {
                id = u.Id,
                full_name = u.FullName,
                email = u.Email,
                created_at = u.CreatedAt,
                email_verified = u.EmailVerified
            }),
            orders = orders.Select(o => new
            {
                id = o.Id,
                created_at = o.CreatedAt,
                total = o.TotalAmount,
                status = o.Status,
                items = o.Items.Select(i => i.ListingTitle),
                buyer = Person(o.UserId)
            })
        });
    }

    /// <summary>
    /// When and where guitars sell, from the finance transactions: by weekday, by time of
    /// year, by sales channel and by price. <paramref name="year"/> narrows it to one
    /// calendar year; without it, everything on record.
    /// </summary>
    [HttpGet("sales")]
    public async Task<IActionResult> GetSales([FromQuery] int? year = null)
    {
        var transactions = await _mongoDbService.GetTransactionsAsync();
        var summary = SalesAnalytics.Summarize(transactions, year, DateTime.UtcNow);

        static object Money(SalesAnalytics.Bucket b) => new
        {
            sales = b.Sales,
            revenue = b.Revenue,
            profit = b.Profit,
            average_profit = b.AverageProfit
        };

        return Ok(new
        {
            year,
            years = summary.Years,
            totals = Money(summary.Totals),
            average_sale_price = summary.AverageSalePrice,
            by_weekday = summary.ByWeekday.Select(w => new { weekday = w.Weekday, totals = Money(w.Totals) }),
            by_month = summary.ByMonth.Select(m => new
            {
                month = m.Month,
                totals = Money(m.Totals),
                occurrences = m.Occurrences,
                sales_per_year = m.SalesPerYear,
                profit_per_year = m.ProfitPerYear
            }),
            by_year_month = summary.ByYearMonth.Select(m => new { year = m.Year, month = m.Month, totals = Money(m.Totals) }),
            by_channel = summary.ByChannel.Select(c => new { channel = c.Channel, totals = Money(c.Totals) }),
            by_price_band = summary.ByPriceBand.Select(b => new
            {
                min = b.Min,
                max = b.Max,
                totals = Money(b.Totals),
                margin = b.Margin
            })
        });
    }
}
