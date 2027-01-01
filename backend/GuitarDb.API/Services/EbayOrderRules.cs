using System.Text.RegularExpressions;
using GuitarDb.API.Models;
using MongoDB.Bson;

namespace GuitarDb.API.Services;

/// <summary>An order as the browser read it from eBay's Orders report.</summary>
public record EbayOrderRow(string? OrderNumber, string? Title, int Quantity, DateOnly? SoldOn, decimal Price, decimal Shipping = 0,
    decimal Refunded = 0, string? Buyer = null, string? BuyerState = null, string? ItemNumber = null, string? CustomLabel = null,
    DateOnly? ShipBy = null, DateOnly? ShippedOn = null, string? Carrier = null, string? Tracking = null);

/// <summary>An order as the eBay orders tab shows it.</summary>
/// <param name="Price">Null when it is only known from an email that did not give one.</param>
/// <param name="Email">The Gmail link of the email it came from.</param>
/// <param name="TransactionId">Its row in Finances, when that is clear.</param>
/// <param name="Payout">That row's revenue.</param>
public record EbayOrderView(string OrderNumber, string Title, int Quantity, DateTime SoldOn, decimal? Price, decimal Shipping,
    decimal Refunded, string Status, string? Buyer, string? BuyerState, string? ItemNumber, DateTime? ShipBy,
    string? TrackingCarrier, string? TrackingNumber, string? Email, string? TransactionId, decimal? Payout);

public static class EbayOrderStatus
{
    public const string ToShip = "to_ship";
    public const string Shipped = "shipped";
    public const string PartlyRefunded = "partly_refunded";
    public const string Refunded = "refunded";
}

/// <summary>
/// Puts together the two places eBay orders come from: the sale emails the brief reads, and the
/// Orders report the owner drops in. Nothing here changes Finances.
/// </summary>
public static class EbayOrderRules
{
    public const string Source = "eBay";

    /// <summary>Null for a row that cannot be an eBay order.</summary>
    public static EbayOrder? Read(EbayOrderRow row, DateTime now)
    {
        var number = (row.OrderNumber ?? "").Trim();
        var title = (row.Title ?? "").Trim();
        if (!Regex.IsMatch(number, @"^\d{2}-\d{5}-\d{5}$") || title.Length == 0 || row.SoldOn is not { } soldOn) return null;
        if (!IsMoney(row.Price) || !IsMoney(row.Shipping) || Day(soldOn) > now.AddDays(1)) return null;

        return new EbayOrder
        {
            OrderNumber = number,
            Title = title.Length <= 500 ? title : title[..500],
            Quantity = Math.Clamp(row.Quantity, 1, 1000),
            SoldOn = Day(soldOn),
            Price = row.Price,
            Shipping = row.Shipping,
            Refunded = Math.Clamp(row.Refunded, 0, row.Price + row.Shipping),
            Buyer = Short(row.Buyer),
            BuyerState = Short(row.BuyerState),
            ItemNumber = Regex.IsMatch(row.ItemNumber ?? "", @"^\d{6,20}$") ? row.ItemNumber : null,
            ListingId = ObjectId.TryParse(row.CustomLabel, out _) ? row.CustomLabel : null,
            ShipBy = row.ShipBy is { } shipBy ? Day(shipBy) : null,
            ShippedOn = row.ShippedOn is { } shipped ? Day(shipped) : null,
            Carrier = Short(row.Carrier),
            Tracking = Regex.IsMatch(row.Tracking ?? "", "^[A-Za-z0-9]{8,40}$") ? row.Tracking : null,
            ImportedAt = now
        };
    }

    private static bool IsMoney(decimal amount) => amount is >= 0 and < 100_000;
    private static DateTime Day(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
    private static string? Short(string? text) => text?.Trim() is { Length: > 0 and <= 80 } kept ? kept : null;

    /// <summary>
    /// Every eBay order once, newest first. The report has the whole story, refunds included, so
    /// it wins; the email still gives its link and the guitar it was matched to.
    /// </summary>
    public static List<EbayOrderView> Combine(
        IEnumerable<EbayOrder> imported, IEnumerable<ShopSale> emailed, IEnumerable<Transaction> books)
    {
        var emails = emailed.Where(s => s.Source == Source).GroupBy(s => s.Reference).ToDictionary(g => g.Key, g => g.First());
        var orders = imported.Select(o => (Order: o, Email: emails.GetValueOrDefault(o.OrderNumber), Priced: true)).ToList();
        var known = orders.Select(o => o.Order.OrderNumber).ToHashSet();
        orders.AddRange(emails.Values.Where(s => !known.Contains(s.Reference)).Select(s => (new EbayOrder
        {
            OrderNumber = s.Reference, Title = s.Title, SoldOn = ShopCalendar.DayOf(s.SoldAt), Price = s.Price ?? 0
        }, (ShopSale?)s, s.Price != null)));

        var rows = Link(orders.Where(o => !IsRefunded(o.Order))
            .Select(o => (o.Order.OrderNumber, o.Order.Title, o.Email?.ListingId ?? o.Order.ListingId)).ToList(), books);

        return orders.OrderByDescending(o => o.Order.SoldOn).ThenByDescending(o => o.Order.OrderNumber).Select(o =>
        {
            var (order, email, priced) = o;
            var row = rows.GetValueOrDefault(order.OrderNumber);
            var tracking = order.Tracking ?? (string.IsNullOrEmpty(row?.TrackingNumber) ? null : row.TrackingNumber);
            return new EbayOrderView(order.OrderNumber, order.Title, order.Quantity, order.SoldOn, priced ? order.Price : null,
                order.Shipping, order.Refunded, StatusOf(order, tracking), order.Buyer, order.BuyerState ?? row?.BuyerState,
                order.ItemNumber, order.ShipBy, order.Tracking != null ? order.Carrier : row?.TrackingCarrier, tracking,
                email?.Email, row?.Id, row?.Revenue);
        }).ToList();
    }

    private static bool IsRefunded(EbayOrder order) => order.Refunded > 0 && order.Refunded >= order.Price + order.Shipping;

    private static string StatusOf(EbayOrder order, string? tracking) =>
        IsRefunded(order) ? EbayOrderStatus.Refunded
        : order.Refunded > 0 ? EbayOrderStatus.PartlyRefunded
        : order.ShippedOn != null || tracking != null ? EbayOrderStatus.Shipped
        : EbayOrderStatus.ToShip;

    /// <summary>
    /// Each order's row in Finances. The listing it was made from settles it. Older orders have
    /// none, so those go by name, and only when one order and one row fit nothing else. Dates are
    /// no help: the books' older ones are placeholders.
    /// </summary>
    private static Dictionary<string, Transaction> Link(
        List<(string Number, string Title, string? ListingId)> orders, IEnumerable<Transaction> books)
    {
        var sold = books.Where(t => t.TransactionType == "sold" && Source.Equals(t.SoldVia?.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        var links = new Dictionary<string, Transaction>();
        foreach (var (number, _, listingId) in orders)
        {
            if (listingId != null && sold.FirstOrDefault(t => t.ListingId == listingId) is { } row && sold.Remove(row)) links[number] = row;
        }

        var pairs = (
            from o in orders.Where(o => !links.ContainsKey(o.Number))
            from t in sold
            where PurchaseRules.IsSameGuitar(o.Title, t.GuitarName)
            select (o.Number, Row: t)).ToList();
        foreach (var (number, row) in pairs)
        {
            if (pairs.Count(p => p.Number == number) == 1 && pairs.Count(p => p.Row == row) == 1) links[number] = row;
        }
        return links;
    }
}
