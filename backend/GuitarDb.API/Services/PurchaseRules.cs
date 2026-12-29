using System.Text.RegularExpressions;
using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;
using MongoDB.Bson;

namespace GuitarDb.API.Services;

/// <summary>What a purchase adds to its finance transaction. A null field is left as it is.</summary>
public record PurchaseFill(DateTime? PurchaseDate, string? Source, string? Reference, decimal? Cost)
{
    public bool IsEmpty => PurchaseDate == null && Source == null && Reference == null && Cost == null;
}

/// <summary>Reads purchases out of Reverb orders, and connects them to the shop's listings and books.</summary>
public static class PurchaseRules
{
    private static readonly HashSet<string> BoughtStatuses = new() { "paid", "shipped", "received", "delivered", "picked_up" };
    private static readonly HashSet<string> ArrivedStatuses = new() { "received", "delivered", "picked_up" };
    private static readonly HashSet<string> CancelledStatuses = new() { "cancelled", "refunded" };

    /// <summary>Null for an order that is not (or not yet) a purchase, or that is only a part.</summary>
    public static ShopPurchase? FromReverb(ReverbOrder order)
    {
        var cancelled = CancelledStatuses.Contains(order.Status);
        if (!cancelled && !BoughtStatuses.Contains(order.Status)) return null;
        if (string.IsNullOrEmpty(order.OrderNumber) || string.IsNullOrEmpty(order.Title)) return null;
        if (PartsListingDetector.IsPartOnly(order.Title, null)) return null;

        return new ShopPurchase
        {
            Key = KeyOf("Reverb", order.OrderNumber),
            Source = "Reverb",
            Reference = order.OrderNumber,
            Title = order.Title,
            BoughtAt = (order.PaidAt ?? order.CreatedAt).UtcDateTime,
            Total = order.Total?.Currency == "USD" ? order.Total.Value : null,
            Carrier = order.ShippingProvider,
            Tracking = order.ShippingCode,
            Arrived = ArrivedStatuses.Contains(order.Status),
            Cancelled = cancelled
        };
    }

    /// <summary>
    /// Pairs purchases with the listings they became. Only a pair with no rival either way
    /// is returned: with two alike guitars in play, a wrong guess would put one guitar's cost
    /// on the other, so that is left for a person.
    /// </summary>
    public static List<(ShopPurchase Purchase, MyListing Listing)> Match(
        IEnumerable<ShopPurchase> purchases, IEnumerable<MyListing> listings)
    {
        var bought = purchases.ToList();
        var taken = bought.Select(p => p.ListingId).OfType<string>().ToHashSet();
        var pairs = (
            from p in bought.Where(p => p.ListingId == null)
            from l in listings
            where l.Id != null && !taken.Contains(l.Id) && string.IsNullOrEmpty(l.SellerId)
                && AddedAt(l) >= p.BoughtAt && IsSameGuitar(p.Title, l.ListingTitle)
            select (Purchase: p, Listing: l)).ToList();

        return pairs.Where(pair =>
            pairs.Count(x => x.Purchase.Key == pair.Purchase.Key) == 1
            && pairs.Count(x => x.Listing.Id == pair.Listing.Id) == 1).ToList();
    }

    /// <summary>
    /// The purchases that still need a listing, for the task board. Looser than
    /// <see cref="Match"/>: with two alike guitars bought and one listed, one is still to do,
    /// whichever it is.
    /// </summary>
    public static List<ShopPurchase> NotYetListed(
        IEnumerable<ShopPurchase> purchases, IEnumerable<MyListing> listings, IReadOnlyCollection<Transaction> books)
    {
        var bought = purchases.ToList();
        var taken = bought.Select(p => p.ListingId).OfType<string>().ToHashSet();
        var free = listings.Where(l => string.IsNullOrEmpty(l.SellerId) && l.Id != null && !taken.Contains(l.Id)).ToList();
        var waiting = new List<ShopPurchase>();
        foreach (var p in bought.Where(p => p.ListingId == null && !p.Cancelled).OrderBy(p => p.BoughtAt))
        {
            // Sold or traded on without ever being listed here.
            if (books.Any(t => t.TransactionType != "for_sale" && Mentions(t.PurchaseReference, p.Reference))) continue;
            if (free.FirstOrDefault(l => AddedAt(l) >= p.BoughtAt && IsSameGuitar(p.Title, l.ListingTitle)) is { } listing)
                free.Remove(listing);
            else
                waiting.Add(p);
        }
        return waiting;
    }

    private static readonly string[] Sources =
        { "Reverb", "PayPal", "Sweetwater", "Gear Exchange", "eBay", "Guitar Center", "Facebook" };

    /// <summary>
    /// A purchase the brief read in an email, under the same key the shop's own API would give
    /// it. Null without a usable order number, which is what tells two reports apart.
    /// </summary>
    public static ShopPurchase? FromEmail(BriefPurchase found, DateTime now)
    {
        var reference = (found.Reference ?? "").Trim().TrimStart('#');
        var title = (found.Title ?? "").Trim();
        if (!Regex.IsMatch(reference, "^[A-Za-z0-9-]{3,40}$") || title.Length is 0 or > 200) return null;
        var source = Sources.FirstOrDefault(s => s.Equals(found.Source?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "Other";
        return new ShopPurchase
        {
            Key = KeyOf(source, reference),
            Source = source,
            Reference = reference,
            Title = title,
            BoughtAt = found.BoughtAt is { } at && at.ToUniversalTime() <= now ? at.ToUniversalTime() : now,
            Total = found.Total is > 0 and < 100_000 ? found.Total : null,
            Carrier = found.Carrier?.Trim(),
            Tracking = found.Tracking?.Trim(),
            Arrived = found.Arrived,
            Cancelled = found.Cancelled
        };
    }

    public static string KeyOf(string source, string reference) =>
        $"{source.ToLowerInvariant().Replace(' ', '-')}:{reference.ToLowerInvariant()}";

    /// <summary>When the listing was added. ScrapedAt moves each time Reverb is read; the id's own timestamp does not.</summary>
    public static DateTime AddedAt(MyListing listing) =>
        ObjectId.TryParse(listing.Id, out var id) ? id.CreationTime : listing.ScrapedAt;

    /// <summary>
    /// What the purchase can fill in on its transaction: blanks, plus the cost while it is
    /// still the asking price the scraper put there. A cost the owner typed, and any row
    /// already sold or with a profit, keeps its figures.
    /// </summary>
    public static PurchaseFill Plan(ShopPurchase purchase, Transaction txn, MyListing listing)
    {
        // Bought somewhere else according to the books, so this is not that purchase.
        if (!string.IsNullOrEmpty(txn.PurchaseReference) && !Mentions(txn.PurchaseReference, purchase.Reference))
            return new(null, null, null, null);

        var costIsOpen = txn.TransactionType == "for_sale" && txn.Revenue == null && txn.Profit == null
            && (txn.PurchasePrice == null || IsUntouchedPlaceholder(txn, listing));
        return new(
            txn.PurchaseDate == null ? ShopCalendar.DayOf(purchase.BoughtAt) : null,
            string.IsNullOrEmpty(txn.PurchaseSource) ? purchase.Source : null,
            string.IsNullOrEmpty(txn.PurchaseReference) ? purchase.Reference : null,
            costIsOpen ? purchase.Total : null);
    }

    /// <summary>ScraperService opens a new guitar's row with its asking price as the cost. Any edit moves UpdatedAt.</summary>
    private static bool IsUntouchedPlaceholder(Transaction txn, MyListing listing) =>
        (txn.UpdatedAt - txn.CreatedAt).Duration() < TimeSpan.FromSeconds(2)
        && (txn.PurchasePrice == listing.Price || txn.PurchasePrice == listing.OriginalPrice);

    private static readonly HashSet<string> FillerWords = new()
    {
        "a", "an", "and", "the", "with", "w", "in", "of", "used", "mint", "guitar", "electric", "acoustic", "case", "hard",
        "gig", "bag", "ohsc", "hsc", "original", "present", "series", "model"
    };

    /// <summary>
    /// Whether two titles, written by two different sellers, are probably the same guitar:
    /// most of the shorter one's telling words appear in the other. Two words are enough
    /// when they are all there is and one is a model number ("Ibanez RGR762").
    /// </summary>
    public static bool IsSameGuitar(string one, string other)
    {
        var a = Words(one);
        var b = Words(other);
        var shared = a.Intersect(b).Count();
        var shorter = Math.Min(a.Count, b.Count);
        var enough = shared >= 3 || (shared == 2 && shorter == 2 && a.Intersect(b).Any(IsModelNumber));
        return enough && shared >= 0.6 * shorter && YearsMeet(one, other) && ModelsMeet(one, other);
    }

    /// <summary>"rgr762" or "az2203n", but not "sg" or "335", which many guitars share, nor "1960s".</summary>
    private static bool IsModelNumber(string word) =>
        word.Length >= 5 && char.IsLetter(word[0]) && word.Any(char.IsDigit);

    /// <summary>
    /// False when each title gives a model number and the other does not have it. Two black
    /// Ibanez Prestiges share most of their words. "AZ2203N-BK" and "AZ2203NBK" do meet.
    /// </summary>
    private static bool ModelsMeet(string one, string other)
    {
        var a = Words(one).Where(IsModelNumber).ToList();
        var b = Words(other).Where(IsModelNumber).ToList();
        return a.Count == 0 || b.Count == 0 || a.Any(Squash(other).Contains) || b.Any(Squash(one).Contains);
    }

    private static string Squash(string title) => Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]", "");

    /// <summary>False when both titles give years and they cannot be the same guitar's.</summary>
    private static bool YearsMeet(string one, string other)
    {
        var a = Years(one);
        var b = Years(other);
        return a.Count == 0 || b.Count == 0 || (a.Min() <= b.Max() && b.Min() <= a.Max());
    }

    // "2019 - Present" runs on.
    private static List<int> Years(string title) =>
        Regex.Matches(title, @"\b(19|20)\d\d\b").Select(m => int.Parse(m.Value))
            .Concat(Regex.IsMatch(title, @"\d\d\d\d\s*-\s*present\b", RegexOptions.IgnoreCase) ? [int.MaxValue] : Array.Empty<int>())
            .ToList();

    /// <summary>Whether a books reference names this order. Several can be typed in one field.</summary>
    public static bool Mentions(string? text, string reference) =>
        !string.IsNullOrEmpty(text) && Regex.IsMatch(text, $@"(?<![A-Za-z0-9]){Regex.Escape(reference)}(?![A-Za-z0-9])");

    // Years are compared apart: Reverb titles carry the model's whole run ("2010 - 2015").
    private static HashSet<string> Words(string title) =>
        Regex.Matches(title.ToLowerInvariant().Replace("'", "").Replace("’", ""), "[a-z0-9]+")
            .Select(m => m.Value)
            .Where(w => !FillerWords.Contains(w) && !Regex.IsMatch(w, @"^(19|20)\d\d$"))
            .ToHashSet();
}
