using GuitarDb.API.Models;
using Stripe;

namespace GuitarDb.API.Services;

/// <summary>
/// Fills a sold guitar's finance transaction with what Stripe actually pays out for it:
/// the charge amount minus Stripe's fees, read from the charge's balance transaction.
///
/// Runs right after a website or in-person card sale is recorded, and again as a catch-up
/// whenever the Transactions tab loads, so a sale whose payout could not be read at the
/// time (Stripe hiccup, balance not settled yet, or a sale that predates this) still gets
/// its revenue. It only ever fills an empty revenue; a figure the admin typed is left alone.
/// </summary>
public class StripePayoutService
{
    private readonly MongoDbService _mongoDbService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<StripePayoutService> _logger;

    public StripePayoutService(
        MongoDbService mongoDbService,
        IConfiguration configuration,
        ILogger<StripePayoutService> logger)
    {
        _mongoDbService = mongoDbService;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Writes the net payout of a just-recorded sale onto its transactions. Never throws:
    /// a sale must not fail because the payout could not be read, and the catch-up will retry.
    /// </summary>
    public async Task FillRevenueForOrderAsync(Order order)
    {
        try
        {
            await FillRevenueAsync(order);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not fill Stripe payout for order {OrderId}", order.Id);
        }
    }

    /// <summary>
    /// Catch-up: fills revenue on every website sale still waiting on the admin that has
    /// none. Returns how many transactions were filled.
    /// </summary>
    public async Task<int> FillMissingRevenueAsync()
    {
        var filled = 0;
        var waiting = await _mongoDbService.GetSiteTransactionsMissingRevenueAsync();
        // One order can cover several waiting rows; look each order up once.
        var seenOrders = new HashSet<string>();

        foreach (var txn in waiting)
        {
            try
            {
                var order = await _mongoDbService.GetLatestSaleOrderForListingAsync(txn.ListingId!);
                if (order?.Id == null || !seenOrders.Add(order.Id)) continue;
                filled += await FillRevenueAsync(order);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not fill Stripe payout for transaction {TransactionId}", txn.Id);
            }
        }

        // A sale whose revenue went in before profit was filled alongside it.
        try
        {
            await _mongoDbService.FillMissingProfitOnSiteSalesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not fill profit on website sales");
        }

        return filled;
    }

    private async Task<int> FillRevenueAsync(Order order)
    {
        if (order.OrderType == OrderType.Deposit || order.Items.Count == 0) return 0;

        var net = await GetOrderNetAsync(order);
        if (net == null) return 0;

        var shares = StripePayoutMath.Allocate(net.Value, order.Items.Select(i => i.Price).ToList());
        var filled = 0;
        for (var i = 0; i < order.Items.Count; i++)
        {
            var item = order.Items[i];
            if (await _mongoDbService.SetTransactionRevenueIfEmptyAsync(item.ListingId, item.ListingTitle, shares[i]))
            {
                filled++;
                _logger.LogInformation(
                    "Filled Stripe payout {Revenue} on the transaction for listing {ListingId} (order {OrderId})",
                    shares[i], item.ListingId, order.Id);
            }
        }
        return filled;
    }

    /// <summary>
    /// Everything Stripe pays out for the order: the sale's own charge plus any deposit
    /// charges credited against it. Null when part of the money did not come through
    /// Stripe (or cannot be read yet), because a partial figure would look like the total.
    /// </summary>
    private async Task<decimal?> GetOrderNetAsync(Order order)
    {
        if (order.PaymentMethod != "stripe" || string.IsNullOrEmpty(order.StripePaymentIntentId)) return null;

        var total = await GetNetAsync(order.StripePaymentIntentId);
        if (total == null) return null;

        foreach (var depositOrderId in order.DepositOrderIds ?? new List<string>())
        {
            var deposit = await _mongoDbService.GetOrderByIdAsync(depositOrderId);
            if (deposit == null) continue;
            if (deposit.PaymentMethod != "stripe" || string.IsNullOrEmpty(deposit.StripePaymentIntentId)) return null;

            var depositNet = await GetNetAsync(deposit.StripePaymentIntentId);
            if (depositNet == null) return null;
            total += depositNet;
        }

        return total;
    }

    /// <summary>Amount minus fees for one payment, in dollars. Null until Stripe has settled it to the balance.</summary>
    private async Task<decimal?> GetNetAsync(string paymentIntentId)
    {
        var client = new StripeClient(_configuration["Stripe:SecretKey"]);
        var intent = await new PaymentIntentService(client).GetAsync(paymentIntentId, new PaymentIntentGetOptions
        {
            Expand = new List<string> { "latest_charge.balance_transaction" }
        });

        var balance = intent.LatestCharge?.BalanceTransaction;
        if (balance == null)
        {
            _logger.LogInformation("No balance transaction yet for payment {PaymentIntentId}", paymentIntentId);
            return null;
        }

        return balance.Net / 100m;
    }
}

public static class StripePayoutMath
{
    /// <summary>
    /// Splits one payout across the guitars in an order in proportion to their prices,
    /// to the cent, with the last one taking the rounding remainder so the shares always
    /// add up to the payout. Falls back to an even split when the prices are all zero.
    /// </summary>
    public static List<decimal> Allocate(decimal net, IReadOnlyList<decimal> prices)
    {
        var shares = new List<decimal>(prices.Count);
        if (prices.Count == 0) return shares;

        var totalPrice = prices.Sum();
        var allocated = 0m;
        for (var i = 0; i < prices.Count - 1; i++)
        {
            var weight = totalPrice > 0 ? prices[i] / totalPrice : 1m / prices.Count;
            var share = Math.Round(net * weight, 2, MidpointRounding.AwayFromZero);
            shares.Add(share);
            allocated += share;
        }
        shares.Add(net - allocated);
        return shares;
    }
}
