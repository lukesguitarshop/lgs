using System.Text.RegularExpressions;
using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

/// <summary>
/// The "Remove ... from the other platforms" task a sale calls for, so one guitar is not sold
/// twice. Reverb sales come from Reverb's orders; every other sale comes from the books, where
/// each path that marks a guitar sold stamps <see cref="Transaction.SoldRecordedAt"/>. Nothing
/// here touches a listing, and only the owner ticks one of these off: no record shows that an
/// eBay or Facebook listing is down.
/// </summary>
public static class RemovalTaskRules
{
    /// <summary>The kind these tasks' keys start with ("delist:reverb:123").</summary>
    public const string Kind = "delist";

    /// <summary>What the key of the brief's own version of this task starts with.</summary>
    private const string BriefPrefix = $"brief:{Kind}-";

    private const string Reverb = "Reverb";
    private const string Website = "the website";
    private const string GearExchange = "Sweetwater Gear Exchange";
    private const string EBay = "eBay";
    private const string Facebook = "Facebook";
    private static readonly string[] Platforms = { Reverb, Website, GearExchange, EBay, Facebook };

    /// <summary>"Sold Via" choices that are money in, but not a guitar leaving the shop.</summary>
    private static readonly HashSet<string> NotSales = new(StringComparer.OrdinalIgnoreCase) { "Insurance", "Restocking Fee" };

    /// <summary>Longest guitar name in a title. The board refuses to save a title over 200 characters.</summary>
    private const int MaxGuitar = 110;

    /// <summary>
    /// How much older than the date typed in Finances the brief's task may be. A sale written
    /// down a few days late is often dated the day it was typed.
    /// </summary>
    private static readonly TimeSpan TypedLateBy = TimeSpan.FromDays(7);

    public static bool IsRemoval(string? key) =>
        key != null && (OwnerTaskRules.KindOf(key) == Kind || key.StartsWith(BriefPrefix));

    /// <param name="start">Older sales are left alone: they were dealt with by hand.</param>
    public static IEnumerable<TaskSeed> FromReverb(IEnumerable<ReverbOrder> orders, DateTime start) =>
        orders.Where(o => ReverbSaleRules.Counts(o) && SoldAt(o) >= start
                && !string.IsNullOrWhiteSpace(o.Title) && !IsCaseOrSupply(o.Title, o.AmountProduct?.Value))
            .Select(o => new TaskSeed($"{Kind}:reverb:{o.OrderNumber}", Title(o.Title!, Reverb), "/admin?tab=orders",
                Day(ShopCalendar.DayOf(SoldAt(o))), $"Sold on Reverb, order {o.OrderNumber}"));

    /// <summary>
    /// Website sales, and those the owner records in Finances. A row stamped sold is one sale:
    /// the day of the stamp is in the key, so a guitar that comes back and sells again gets a
    /// new task, while editing the row does not.
    /// </summary>
    /// <param name="briefTasks">The brief may have read about a sale before the owner typed it in.</param>
    public static IEnumerable<TaskSeed> FromBooks(IEnumerable<Transaction> books, IReadOnlyCollection<MyListing> listings,
        IReadOnlyCollection<OwnerTask> briefTasks, DateTime start)
    {
        foreach (var sale in books.Where(t => t.TransactionType == "sold" && t.SoldRecordedAt >= start))
        {
            // Dated before this began: an old sale written down late.
            if (sale.Date < ShopCalendar.DayOf(start) || NotSales.Contains(sale.SoldVia?.Trim() ?? "")) continue;
            var soldOn = PlatformOf(sale.SoldVia);
            // Its Reverb order makes the task.
            if (soldOn == Reverb) continue;
            var listing = listings.FirstOrDefault(l =>
                sale.ListingId != null ? l.Id == sale.ListingId : l.ListingTitle == sale.GuitarName);
            // Never for sale here, or a guest seller's own guitar.
            if (listing == null || !string.IsNullOrEmpty(listing.SellerId)) continue;
            if (IsCaseOrSupply(sale.GuitarName, listing.Price)) continue;
            // The site records its own sales at once, so the brief cannot have been first.
            if (soldOn != Website && briefTasks.Any(t => Covers(t, sale))) continue;

            yield return new($"{Kind}:books:{sale.Id}:{Day(ShopCalendar.DayOf(sale.SoldRecordedAt!.Value))}",
                Title(sale.GuitarName, soldOn), $"/finances?txn={sale.Id}", Day(sale.Date),
                soldOn == Website ? "Sold on the website"
                    : string.IsNullOrWhiteSpace(sale.SoldVia) ? "Sold, from Finances" : $"Sold via {sale.SoldVia.Trim()}, from Finances");
        }
    }

    /// <summary>The platform a "Sold Via" names, or null for one that is only a way to pay ("Cash").</summary>
    private static string? PlatformOf(string? soldVia) => (soldVia ?? "").Trim().ToLowerInvariant() switch
    {
        "reverb" => Reverb,
        "lukesguitarshop.com" => Website,
        "gear exchange" or "sweetwater" or "sweetwater gear exchange" => GearExchange,
        "ebay" => EBay,
        "facebook" or "facebook marketplace" => Facebook,
        _ => null
    };

    private static string Title(string guitar, string? soldOn)
    {
        guitar = guitar.Trim();
        if (guitar.Length > MaxGuitar) guitar = guitar[..(MaxGuitar - 1)].TrimEnd() + "…";
        // The site takes its own listing down when a guitar sells on Reverb (ReverbSalesService).
        var others = Platforms.Where(p => p != soldOn && !(soldOn == Reverb && p == Website)).ToList();
        return $"Remove {guitar} from {string.Join(", ", others.SkipLast(1))} and {others[^1]}";
    }

    private static bool Covers(OwnerTask briefTask, Transaction sale)
    {
        if (!IsRemoval(briefTask.Key) || briefTask.CreatedAt < sale.Date - TypedLateBy) return false;
        var named = Regex.Match(briefTask.Title, @"^\s*(?:remove|delist|take)\s+(?:the\s+)?(?<guitar>.+?)\s+(?:from|off|down)\b", RegexOptions.IgnoreCase);
        return PurchaseRules.IsSameGuitar(named.Success ? named.Groups["guitar"].Value : briefTask.Title, sale.GuitarName);
    }

    private static DateTime SoldAt(ReverbOrder order) => (order.PaidAt ?? order.CreatedAt).UtcDateTime;

    private static string Day(DateTime day) => day.ToString("yyyy-MM-dd");

    // ---- Cases and supplies ----

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.Compiled;

    /// <summary>Below this, a title that ends on a case is the case. Above it, a guitar in its case.</summary>
    private const decimal GuitarPrice = 300m;

    private const string CaseNoun = @"(cases?|gig\s?bags?)";

    /// <summary>"SKB 1SKB-66 Deluxe Guitar Case": the maker sells nothing else.</summary>
    private static readonly Regex CaseMaker = new(
        $@"^\s*((new|used|vintage|mint|\d{{4}})\s+)*(skb|gator|hiscox|calton|tkl|hoffee|enki|reunion\s+blues|mono)\b.*\b{CaseNoun}\b", Opts);

    private static readonly Regex CaseFor = new($@"\b{CaseNoun}\s+for\b(?!\s+sale)", Opts);

    private static readonly Regex EndsOnCase = new($@"\b{CaseNoun}[\s.!]*$", Opts);

    private static readonly Regex EndsOnSupply = new(
        @"\b(strings|straps?|picks|cables?|capos?|humidifiers?|polish|shipping\s+box(es)?|boxes|stands?|wall\s+hangers?)[\s.!]*$", Opts);

    /// <summary>Where a title's name ends and its extras begin: "Les Paul w/ hard case", "RG550 - Case".</summary>
    private static readonly Regex Extras = new(@"\s[-–—|]\s|[,(\[+&]|\bw/|\b(with|and|includes|including)\b", Opts);

    /// <summary>
    /// True when the title plainly names a case or a supply. Anything unclear counts as gear:
    /// a needless task costs a click, a missing one can sell a guitar twice.
    /// </summary>
    public static bool IsCaseOrSupply(string title, decimal? price)
    {
        var name = Extras.Split(title, 2)[0];
        return CaseMaker.IsMatch(name) || CaseFor.IsMatch(name) || EndsOnSupply.IsMatch(name)
            || (price < GuitarPrice && EndsOnCase.IsMatch(name));
    }
}
