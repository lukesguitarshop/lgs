using System.Text.RegularExpressions;
using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

/// <summary>What an emailed sale adds to its transaction. A null field is left as it is.</summary>
public record EmailedSaleFill(decimal? SalePrice, string? BuyerState, string? Carrier, string? Tracking);

/// <summary>
/// Reads the sales the brief found in marketplace emails, and works out which guitar each is.
/// A wrong guess would take a guitar off the shop, so anything but one clear match is left to
/// the owner.
/// </summary>
public static class EmailedSaleRules
{
    /// <summary>Spelled as in Finances. Reverb and website sales reach the shop by themselves.</summary>
    private static readonly string[] Sources = { "Gear Exchange", "eBay", "Facebook" };

    /// <summary>The owner may write a sale down with a slightly earlier date than the email's.</summary>
    private static readonly TimeSpan DatedEarlyBy = TimeSpan.FromDays(3);

    /// <summary>"ebay:10-15633-08576", or null without a known marketplace and a usable order number.</summary>
    public static string? KeyOf(BriefSale found) =>
        Order(found) is var (source, reference) ? PurchaseRules.KeyOf(source, reference) : null;

    private static (string Source, string Reference)? Order(BriefSale found)
    {
        var source = Sources.FirstOrDefault(s => s.Equals(found.Source?.Trim(), StringComparison.OrdinalIgnoreCase));
        var reference = (found.Reference ?? "").Trim().TrimStart('#');
        return source != null && Regex.IsMatch(reference, "^[A-Za-z0-9-]{3,40}$") ? (source, reference) : null;
    }

    /// <summary>Null without everything needed to act on it, the email it came from included.</summary>
    public static ShopSale? Read(BriefSale found, DateTime now)
    {
        var title = (found.Title ?? "").Trim();
        if (Order(found) is not var (source, reference) || title.Length is 0 or > 200) return null;
        if (found.SoldAt?.ToUniversalTime() is not { } soldAt || soldAt > now || OwnerDeskService.GmailLink(found.Email) is not { } email) return null;
        return new ShopSale
        {
            Key = PurchaseRules.KeyOf(source, reference), Source = source, Reference = reference, Title = title,
            SoldAt = soldAt, Price = found.Price is > 0 and < 100_000 ? found.Price : null, Email = email
        };
    }

    /// <summary>What to do about a sale, and the guitar it is when that is clear.</summary>
    public static (string Result, MyListing? Listing) Match(
        ShopSale sale, IEnumerable<MyListing> listings, IReadOnlyCollection<Transaction> books)
    {
        var alike = listings.Where(l => l.Id != null && string.IsNullOrEmpty(l.SellerId)
            && PurchaseRules.AddedAt(l) <= sale.SoldAt && PurchaseRules.IsSameGuitar(sale.Title, l.ListingTitle)).ToList();
        // Marketplace listings are made from the site's, so the very same title settles it.
        var same = alike.Where(l => l.ListingTitle.Trim().Equals(sale.Title, StringComparison.OrdinalIgnoreCase)).ToList();
        if (same.Count > 0) alike = same;

        var live = alike.Where(l => !l.Disabled).ToList();
        var byHand = alike.Where(l => l.Disabled && TakenDownByHand(books.FirstOrDefault(t => t.ListingId == l.Id), sale)).ToList();
        return (live.Count, byHand.Count) switch
        {
            (1, 0) => (ShopSaleResult.Marked, live[0]),
            (0, 1) => (ShopSaleResult.ByHand, byHand[0]),
            (0, > 1) => (ShopSaleResult.ByHand, null),
            _ => (ShopSaleResult.Unclear, null)
        };
    }

    /// <summary>
    /// The owner got there first: disabled it and has not written it up yet, or already has. One
    /// sold on Reverb or the website is another matter: this email is then a second sale.
    /// </summary>
    private static bool TakenDownByHand(Transaction? row, ShopSale sale) =>
        row?.TransactionType == "for_sale"
        || (row?.TransactionType == "sold" && row.SoldVia is not ("Reverb" or RemovalTaskRules.Website)
            && row.Date >= sale.SoldAt.Date - DatedEarlyBy);

    /// <summary>
    /// The blanks an email can fill on the sale's row, or null when there are none. Marketplace
    /// emails give no fees or payout, so revenue and profit stay the owner's to enter.
    /// </summary>
    public static EmailedSaleFill? Plan(Transaction row, ShopSale sale, BriefSale found)
    {
        // Put back on sale, or written up as another sale.
        if (row.TransactionType != "sold" || !sale.Source.Equals(row.SoldVia, StringComparison.OrdinalIgnoreCase)
            || row.Date < sale.SoldAt.Date - DatedEarlyBy) return null;

        var state = (found.BuyerState ?? "").Trim().ToUpperInvariant();
        var tracking = (found.Tracking ?? "").Replace(" ", "");
        var carrier = (found.Carrier ?? "").Trim();
        var addTracking = string.IsNullOrEmpty(row.TrackingNumber) && Regex.IsMatch(tracking, "^[A-Za-z0-9]{8,40}$");
        var fill = new EmailedSaleFill(
            row.SalePrice == null ? sale.Price : null,
            string.IsNullOrEmpty(row.BuyerState) && Regex.IsMatch(state, "^[A-Z]{2}$") ? state : null,
            addTracking && carrier.Length is > 0 and <= 40 ? carrier : null,
            addTracking ? tracking : null);
        return fill == new EmailedSaleFill(null, null, null, null) ? null : fill;
    }
}
