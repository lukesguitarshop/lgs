using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

/// <summary>A task the shop's records call for right now.</summary>
/// <param name="EndOnReverb">The shop listing whose Reverb listing should be ended (<see cref="SoldListingEnder"/>).</param>
public record TaskSeed(string Key, string Title, string Path, string? DueDate = null, string Notes = "", string? EndOnReverb = null)
{
    public OwnerTask ToTask() => new()
    {
        Key = Key, Title = Title, Notes = Notes, Path = Path, DueDate = DueDate, Source = OwnerTaskSource.Shop,
        EndOnReverb = EndOnReverb
    };
}

/// <summary>What bringing the board up to date takes.</summary>
public record TaskSyncPlan(List<TaskSeed> Add, List<OwnerTask> Finish, List<OwnerTask> Reopen);

/// <summary>
/// Works out the shop's own tasks from its records. They follow a guitar from the day it is
/// bought to the day it ships: list it (one card, which covers it arriving and its photos),
/// then pack and ship it. Taking a sold one off the other platforms is in
/// <see cref="RemovalTaskRules"/>. Offers and messages are not tasks (they raise alerts). Each has a key naming
/// the thing it is about, so the same order never gets two tasks, and a task whose reason
/// has gone away (listed, shipped) can be ticked off.
/// </summary>
public static class OwnerTaskRules
{
    /// <summary>An order older than this with no tracking is an old record, not a parcel to pack.</summary>
    private static readonly TimeSpan ShippableFor = TimeSpan.FromDays(45);

    /// <summary>Same test as the Orders tab's "To ship" filter (frontend/lib/order-filters.ts).</summary>
    public static bool NeedsShipping(Order order, DateTime now) =>
        order.Status.ToLowerInvariant() is "completed" or "paid"
        && order.OrderType == OrderType.Sale
        && order.Fulfillment != OrderFulfillment.HandedOver
        && string.IsNullOrEmpty(order.TrackingNumber)
        && order.CreatedAt >= now - ShippableFor;

    public static bool IsStuckMerch(Order order) =>
        order.OrderType == OrderType.Merch
        && order.Status.ToLowerInvariant() is not ("cancelled" or "delivered" or "shipped")
        && order.Printful?.Status is PrintfulStatus.SubmitFailed or PrintfulStatus.Failed
            or PrintfulStatus.OnHold or PrintfulStatus.Canceled;

    public static IEnumerable<TaskSeed> FromOrders(IEnumerable<Order> orders, DateTime now)
    {
        foreach (var order in orders)
        {
            if (NeedsShipping(order, now))
                yield return new($"order:{order.Id}", $"Ship {Titles(order)}", $"/order/{order.Id}", ShipBy(order.CreatedAt),
                    Notes: BuyerOf(order) is { Length: > 0 } buyer ? $"For {buyer}" : "");
            else if (IsStuckMerch(order))
                yield return new($"merch:{order.Id}", $"Fix stuck merch order: {Titles(order)}",
                    "/admin/other-tools?tab=merch", Notes: order.Printful?.Error ?? "");
        }
    }

    public static IEnumerable<TaskSeed> FromReverb(IEnumerable<ReverbOrder> awaitingShipment) =>
        awaitingShipment
            .Where(o => o.Status == "paid" && string.IsNullOrEmpty(o.ShippingCode))
            .Select(o => new TaskSeed($"reverb-sale:{o.OrderNumber}",
                $"{(o.LocalPickup == true ? "Hand over" : "Ship")} {o.Title} (Reverb)", "/admin?tab=orders",
                ShipBy((o.PaidAt ?? o.CreatedAt).UtcDateTime),
                Notes: $"Order {o.OrderNumber}" + (string.IsNullOrEmpty(o.BuyerName) ? "" : $" for {o.BuyerName}")));

    public static IEnumerable<TaskSeed> FromTradeIns(IEnumerable<TradeInRequest> requests)
    {
        foreach (var r in requests)
        {
            var guitar = $"{r.Brand} {r.Model}".Trim();
            var step = r.Status switch
            {
                TradeInStatus.Submitted => $"Make an offer on the {guitar} trade-in",
                TradeInStatus.Accepted when r.Shipping.ReturnAddress != null && !TradeInRules.ShippingPaperworkReady(r)
                    => $"Make the shipping label for the {guitar} trade-in",
                TradeInStatus.Received => $"Inspect the {guitar} trade-in",
                TradeInStatus.Inspected => $"Finish the {guitar} trade-in",
                TradeInStatus.Completed when r.Payout.PaidAt == null
                    && r.Offers.LastOrDefault()?.AcceptedType == TradeInOfferType.Cash => $"Pay for the {guitar} trade-in",
                _ => null
            };
            if (step != null) yield return new($"trade-in:{r.Id}:{r.Status}", step, $"/admin/trade-ins/{r.Id}");
        }
    }

    /// <summary>
    /// A finished trade-in is a guitar in hand that still has to go up for sale. What it cost
    /// is the accepted offer, in cash or in store credit; the prepaid label is not recorded.
    /// The books date it from the day that offer was accepted.
    /// </summary>
    public static IEnumerable<ShopPurchase> TradedIn(IEnumerable<TradeInRequest> requests, DateTime since) =>
        requests.Where(r => r.Payout.CompletedAt >= since)
            .Select(r => (Request: r, Accepted: r.Offers.LastOrDefault(o => o.AcceptedAt != null)))
            .Select(t => new ShopPurchase
            {
                Key = $"traded:{t.Request.Id}",
                Source = "Trade",
                Reference = t.Request.Id!,
                Title = $"{t.Request.Brand} {t.Request.Model}".Trim(),
                BoughtAt = t.Accepted?.AcceptedAt ?? t.Request.CreatedAt,
                Total = ValueGiven(t.Accepted),
                Arrived = true
            });

    private static decimal? ValueGiven(TradeInOffer? accepted) => accepted?.AcceptedType switch
    {
        TradeInOfferType.Cash => accepted.CashOffer,
        TradeInOfferType.Credit => accepted.StoreCreditOffer,
        _ => null
    };

    public static IEnumerable<TaskSeed> FromHolds(IEnumerable<Reservation> needingReview, Func<Reservation, string> guitar) =>
        needingReview.Where(r => r.IsActive).Select(r => new TaskSeed($"hold:{r.Id}",
            $"Decide on the hold for {guitar(r)}", $"/admin/reservations/{r.Id}", Notes: r.NeedsReviewReason ?? ""));

    /// <summary>
    /// Compares what the shop needs with the shop tasks already saved. A kind in
    /// <paramref name="unchecked"/> (its source could not be read this time) is left as it
    /// is: not hearing from Reverb does not mean every parcel went out.
    /// </summary>
    public static TaskSyncPlan Plan(IReadOnlyCollection<TaskSeed> seeds, IReadOnlyCollection<OwnerTask> saved, IReadOnlySet<string>? @unchecked = null)
    {
        var needed = seeds.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.First());
        var known = saved.Where(t => t.Key != null).ToDictionary(t => t.Key!);

        return new TaskSyncPlan(
            Add: needed.Values.Where(s => !known.ContainsKey(s.Key)).ToList(),
            Finish: known.Values.Where(t => !t.Dismissed && t.Status != OwnerTaskStatus.Done
                && !needed.ContainsKey(t.Key!) && @unchecked?.Contains(KindOf(t.Key!)) != true).ToList(),
            // Only what the brief itself ticked off. If the owner closed it, it stays closed.
            Reopen: known.Values.Where(t => !t.Dismissed && t.Status == OwnerTaskStatus.Done
                && t.AutoFinished && needed.ContainsKey(t.Key!)).ToList());
    }

    /// <summary>
    /// The order number a brief's task is about is one the shop already has a task for. The
    /// same sale often arrives twice, from an API and from an email. One order calls for two
    /// jobs, though: shipping it does not cover taking it off the other platforms, or the
    /// other way round.
    /// </summary>
    public static bool IsCovered(string key, string? reference, IEnumerable<string> shopKeys) =>
        !string.IsNullOrWhiteSpace(reference)
        && shopKeys.Where(k => RemovalTaskRules.IsRemoval(k) == RemovalTaskRules.IsRemoval(key))
            .Any(k => k.Split(':').Contains(reference.Trim().TrimStart('#').ToLowerInvariant()));

    /// <summary>One card per guitar not listed yet. Arriving and photos are part of listing it, not cards of their own.</summary>
    public static IEnumerable<TaskSeed> FromPurchases(IEnumerable<ShopPurchase> purchases)
    {
        foreach (var p in purchases)
        {
            var notes = $"Bought from {p.Source}, order {p.Reference}"
                + (string.IsNullOrEmpty(p.Tracking) ? "" : $". {p.Carrier} {p.Tracking}".TrimEnd());
            yield return new(ListKey(p.Key), $"List {p.Title}", "/admin?tab=listings", Notes: notes);
        }
    }

    /// <summary>The key of a purchase's "List" card.</summary>
    public static string ListKey(string purchaseKey) => $"{purchaseKey}:list";

    public static string KindOf(string key) => key.Split(':')[0];

    /// <summary>Reverb's rule, used for the shop's own orders too: within 3 business days of payment.</summary>
    public static string ShipBy(DateTime paidAt)
    {
        var day = ShopCalendar.DayOf(paidAt);
        for (var left = 3; left > 0;)
        {
            day = day.AddDays(1);
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) left--;
        }
        return day.ToString("yyyy-MM-dd");
    }

    public static bool IsDay(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", out _);

    public static string Titles(Order order) => string.Join(", ", order.Items.Select(i => i.ListingTitle));

    private static string? BuyerOf(Order order) =>
        !string.IsNullOrEmpty(order.BuyerName) ? order.BuyerName : order.ShippingAddress.FullName;
}
