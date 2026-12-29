using System.Text.RegularExpressions;
using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

/// <summary>
/// Makes a Reverb sale count on the site the way a website sale does. The guitar comes off
/// the shop, leaves any cart, its open offers are declined and a hold on it is flagged; its
/// finance transaction becomes sold via Reverb, with the payout after Reverb's fees as the
/// revenue, plus tracking. Only blanks are filled there; the admin's figures are kept.
///
/// <see cref="ReverbSalesSyncService"/> runs it every few minutes, and the Reverb Orders tab
/// runs it for the orders it shows.
/// </summary>
public class ReverbSalesService
{
    private const int SyncMaxPages = 4;

    private readonly ReverbOrdersClient _client;
    private readonly MongoDbService _mongoDbService;
    private readonly EmailService _emailService;
    private readonly ILogger<ReverbSalesService> _logger;
    // The tab and the background run can overlap; one at a time, so no buyer is emailed twice.
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly OwnerAlertService _alerts;

    public ReverbSalesService(
        ReverbOrdersClient client,
        MongoDbService mongoDbService,
        EmailService emailService,
        IConfiguration configuration,
        ILogger<ReverbSalesService> logger,
        OwnerAlertService alerts)
    {
        _alerts = alerts;
        _client = client;
        _mongoDbService = mongoDbService;
        _emailService = emailService;
        _logger = logger;
        Enabled = configuration.GetValue("ReverbApi:SyncSales", true);
        ChecksReverbInBackground = Enabled && configuration.GetValue("ReverbApi:BackgroundChecks", true);
    }

    /// <summary>
    /// False on the dev site, which has the real shop's API key and a copy of its customers:
    /// orders are shown there, but nothing is written, emailed or sent to Reverb.
    /// </summary>
    public bool Enabled { get; }

    /// <summary>
    /// False while ReverbApi:BackgroundChecks is off: nothing asks Reverb about orders on a
    /// timer, but opening the Reverb Orders tab still settles sales and adds tracking.
    /// </summary>
    public bool ChecksReverbInBackground { get; }

    /// <summary>Everything Reverb has touched in the last month.</summary>
    public async Task SyncRecentAsync(CancellationToken cancellationToken)
    {
        var since = DateTime.UtcNow.AddDays(-30);
        for (var page = 1; page <= SyncMaxPages; page++)
        {
            var result = await _client.GetOrdersAsync(false, page, 50, since, cancellationToken);
            await ApplyAsync(result.Orders ?? new List<ReverbOrder>());
            if (page >= result.TotalPages) break;
        }
    }

    /// <summary>
    /// Settles these orders on the site. Returns each order's finance transaction by order
    /// number; an order whose guitar is not in the books has no entry.
    /// </summary>
    public async Task<Dictionary<string, Transaction>> ApplyAsync(IReadOnlyCollection<ReverbOrder> orders)
    {
        var result = new Dictionary<string, Transaction>();
        if (Enabled) await TellOwnerAsync(orders);
        var itemIds = orders.SelectMany(ReverbSaleRules.ItemIds).Distinct().ToList();
        if (itemIds.Count == 0) return result;

        await _gate.WaitAsync();
        try
        {
            var byItemId = new Dictionary<string, MyListing>();
            foreach (var listing in await _mongoDbService.GetMyListingsByReverbItemIdsAsync(itemIds))
            {
                if (ReverbSaleRules.ItemIdOf(listing.ReverbLink) is { } id) byItemId[id] = listing;
            }

            // Oldest first, so a guitar sold twice (the first sale fell through) reads in order.
            foreach (var order in orders.OrderBy(o => o.CreatedAt))
            {
                var listing = ReverbSaleRules.ItemIds(order).Select(byItemId.GetValueOrDefault).FirstOrDefault(l => l != null);
                if (listing?.Id == null) continue;

                try
                {
                    var txn = await SettleAsync(order, listing);
                    // A guitar sold some other way is in the books, but not for this order.
                    if (txn?.ReverbOrderNumber == order.OrderNumber) result[order.OrderNumber] = txn;
                }
                catch (Exception ex)
                {
                    // One order's trouble must not hold up the rest; the next run retries it.
                    _logger.LogError(ex, "Could not settle Reverb order {OrderNumber}", order.OrderNumber);
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        return result;
    }

    /// <summary>
    /// Alerts for sales just paid, whether or not the guitar is on the site. Older ones are
    /// skipped so that turning this on does not announce a month of sales; the alert's key
    /// keeps the later runs of the same day quiet.
    /// </summary>
    private async Task TellOwnerAsync(IEnumerable<ReverbOrder> orders)
    {
        foreach (var order in orders.Where(o => ReverbSaleRules.IsNewSale(o, DateTime.UtcNow)))
        {
            await _alerts.RaiseAsync(OwnerAlertType.Order, $"reverb:{order.OrderNumber}",
                $"Sold on Reverb: ${order.AmountProduct?.Value ?? order.Total?.Value:N0}",
                $"{order.Title} — {order.BuyerName}", "/admin?tab=orders", email: true);
        }
    }

    private async Task<Transaction?> SettleAsync(ReverbOrder order, MyListing listing)
    {
        if (Enabled && ReverbSaleRules.Counts(order) && !await _mongoDbService.IsReverbSaleHandledAsync(order.OrderNumber))
        {
            await TakeOffShopAsync(order, listing);
            // Last, so a run that dies halfway is picked up again. Once only, so a guitar
            // the admin puts back on sale after a return stays on sale.
            await _mongoDbService.MarkReverbSaleHandledAsync(order.OrderNumber, listing.Id!);
        }

        var txn = await _mongoDbService.GetTransactionByListingIdAsync(listing.Id!, listing.ListingTitle);
        if (txn == null || !Enabled) return txn;

        var fill = ReverbSaleRules.Plan(txn, order);
        if (fill == null || !await _mongoDbService.ApplyReverbSaleAsync(txn, listing.Id!, fill)) return txn;

        _logger.LogInformation("Filled transaction {TransactionId} from Reverb order {OrderNumber}", txn.Id, order.OrderNumber);
        return await _mongoDbService.GetTransactionByIdAsync(txn.Id!);
    }

    /// <summary>What an in-person sale does to a listing (InPersonCheckoutService), for one sold on Reverb.</summary>
    private async Task TakeOffShopAsync(ReverbOrder order, MyListing listing)
    {
        var listingIds = new List<string> { listing.Id! };
        await _mongoDbService.DisableListingsByIdsAsync(listingIds);
        await _mongoDbService.DeletePendingCartItemByListingAsync(listing.Id!);

        // A deposit may have been paid on the hold, so ending it is the admin's call.
        var reservation = await _mongoDbService.GetActiveReservationByListingAsync(listing.Id!);
        if (reservation?.Id != null && reservation.IsActive)
        {
            await _mongoDbService.FlagReservationForReviewAsync(
                reservation.Id,
                $"Sold on Reverb (order {order.OrderNumber}) while this hold was active. " +
                "Confirm the Reverb buyer was the holder, or release the hold.");
        }

        foreach (var offer in await _mongoDbService.RejectAllOffersOnListingsAsync(listingIds))
        {
            await TellBuyerAsync(offer.BuyerId, listing, offer.CurrentOfferAmount);
        }
        foreach (var conversation in await _mongoDbService.RejectAllConversationOffersOnListingsAsync(listingIds))
        {
            if (conversation.ActiveOfferBy != null && conversation.ActiveOfferAmount.HasValue)
                await TellBuyerAsync(conversation.ActiveOfferBy, listing, conversation.ActiveOfferAmount.Value);
        }

        _logger.LogInformation("Took listing {ListingId} off the shop: sold in Reverb order {OrderNumber}", listing.Id, order.OrderNumber);
    }

    private async Task TellBuyerAsync(string buyerId, MyListing listing, decimal offered)
    {
        var buyer = await _mongoDbService.GetUserByIdAsync(buyerId);
        if (buyer?.Email == null) return;
        _ = _emailService.SendOfferRejectedNotificationAsync(
            buyer.Email, listing.ListingTitle, offered, "This item was purchased by another buyer.");
    }
}

/// <summary>Checks Reverb for new sales, so a guitar sold there does not stay for sale here.</summary>
public class ReverbSalesSyncService : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(5);

    private readonly ReverbSalesService _sales;
    private readonly ILogger<ReverbSalesSyncService> _logger;

    public ReverbSalesSyncService(ReverbSalesService sales, ILogger<ReverbSalesSyncService> logger)
    {
        _sales = sales;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_sales.ChecksReverbInBackground) return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _sales.SyncRecentAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Could not check Reverb for new sales");
            }

            await Task.Delay(Every, stoppingToken);
        }
    }
}

/// <summary>What a Reverb order adds to its transaction. A null field is left as it is.</summary>
public record ReverbSaleFill(
    string OrderNumber,
    DateTime? SaleDate,
    decimal? Revenue,
    decimal? Profit,
    string? TrackingCarrier,
    string? TrackingNumber);

public static class ReverbSaleRules
{
    private static readonly HashSet<string> SoldStatuses = new() { "paid", "shipped", "picked_up", "received" };

    /// <summary>The money is in and the sale stands (not unpaid, under review, blocked or cancelled).</summary>
    public static bool IsSold(ReverbOrder order) => SoldStatuses.Contains(order.Status);

    /// <summary>
    /// A standing sale recent enough to act on. Older ones are the admin's own records, same
    /// as for website sales.
    /// </summary>
    public static bool Counts(ReverbOrder order) =>
        IsSold(order)
        && !string.IsNullOrEmpty(order.OrderNumber)
        && order.CreatedAt.UtcDateTime >= MongoDbService.StripePayoutFillStart;

    /// <summary>A standing sale paid within the last day.</summary>
    public static bool IsNewSale(ReverbOrder order, DateTime now) =>
        Counts(order) && (order.PaidAt ?? order.CreatedAt).UtcDateTime >= now.AddDays(-1);

    /// <summary>The order's listing id, from its API link and its reverb.com/item link.</summary>
    public static IEnumerable<string> ItemIds(ReverbOrder order)
    {
        var api = Regex.Match(order.Links?.Listing?.Href ?? "", @"/listings/(\d+)");
        var ids = new[] { api.Success ? api.Groups[1].Value : null, ItemIdOf(order.Links?.WebListing?.Href) };
        return ids.OfType<string>().Distinct();
    }

    /// <summary>The numeric id in a reverb.com/item/123-some-guitar link. The slug changes with the title; the id does not.</summary>
    public static string? ItemIdOf(string? link)
    {
        var match = Regex.Match(link ?? "", @"/item/(\d+)");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>What to write on the transaction for this order, or null when there is nothing to do.</summary>
    public static ReverbSaleFill? Plan(Transaction txn, ReverbOrder order)
    {
        if (!Counts(order)) return null;

        var known = txn.ReverbOrderNumber == order.OrderNumber;
        DateTime? saleDate = null;
        if (txn.TransactionType == "for_sale")
        {
            // Already marked sold once from this order, and put back by the admin.
            if (known) return null;
            saleDate = ShopCalendar.DayOf((order.PaidAt ?? order.CreatedAt).UtcDateTime);
        }
        else if (txn.TransactionType != "sold"
            || !string.Equals(txn.SoldVia, "Reverb", StringComparison.OrdinalIgnoreCase)
            || (txn.ReverbOrderNumber != null && !known))
        {
            return null;
        }

        var payout = order.Payout?.Currency == "USD" ? order.Payout.Value : null;
        var revenue = txn.Revenue == null ? payout : null;
        decimal? profit = revenue != null && txn.Profit == null
            ? MongoDbService.ProfitOf(revenue.Value, txn.PurchasePrice, txn.ShippingCost)
            : null;

        var addTracking = string.IsNullOrEmpty(txn.TrackingNumber) && !string.IsNullOrEmpty(order.ShippingCode);
        var carrier = addTracking ? order.ShippingProvider : null;
        var tracking = addTracking ? order.ShippingCode : null;

        if (known && revenue == null && tracking == null) return null;
        return new ReverbSaleFill(order.OrderNumber, saleDate, revenue, profit, carrier, tracking);
    }
}
