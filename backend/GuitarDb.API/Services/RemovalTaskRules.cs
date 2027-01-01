using System.Text.RegularExpressions;
using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

/// <summary>
/// The "Remove ... from the other platforms" task for a sale the shop recorded by itself, so one
/// guitar is not sold twice: on Reverb, on the website, or read by the brief in an email
/// (<see cref="EmailedSaleRules"/>). A guitar the owner disables or marks sold by hand gets
/// none: the owner is there, and disabling opens every marketplace. In all three the site's own
/// listing is already down, and <see cref="SoldListingEnder"/> then ends the one on Reverb. Only the
/// owner ticks a task off, since no record shows that an eBay or Facebook listing is gone.
/// </summary>
public static class RemovalTaskRules
{
    /// <summary>The kind these tasks' keys start with ("delist:reverb:123").</summary>
    public const string Kind = "delist";

    /// <summary>What the key of the brief's own version of this task starts with.</summary>
    private const string BriefPrefix = $"brief:{Kind}-";

    public const string Website = "lukesguitarshop.com";
    private const string Reverb = "Reverb";
    private static readonly string[] Platforms = { Reverb, "Gear Exchange", "eBay", "Facebook" };

    /// <summary>Longest guitar name in a title. The board refuses to save a title over 200 characters.</summary>
    private const int MaxGuitar = 110;

    public static bool IsRemoval(string? key) =>
        key != null && (OwnerTaskRules.KindOf(key) == Kind || key.StartsWith(BriefPrefix));

    /// <param name="start">Older sales are left alone: they were dealt with by hand.</param>
    public static IEnumerable<TaskSeed> FromReverb(IEnumerable<ReverbOrder> orders, DateTime start) =>
        orders.Where(o => ReverbSaleRules.Counts(o) && SoldAt(o) >= start
                && !string.IsNullOrWhiteSpace(o.Title) && !IsCaseOrSupply(o.Title, o.AmountProduct?.Value))
            .Select(o => new TaskSeed($"{Kind}:reverb:{o.OrderNumber}", Title(o.Title!, Reverb), "/admin?tab=orders",
                Day(ShopCalendar.DayOf(SoldAt(o))), $"Sold on Reverb, order {o.OrderNumber}"));

    /// <summary>
    /// Website sales, in person and holds turned into a sale included. The day of the stamp is in
    /// the key, so a guitar that comes back and sells again gets a new task, while editing the
    /// row does not.
    /// </summary>
    public static IEnumerable<TaskSeed> FromWebsite(IEnumerable<Transaction> books, IReadOnlyCollection<MyListing> listings, DateTime start)
    {
        foreach (var sale in books.Where(t => t.TransactionType == "sold" && t.SoldVia == Website && t.SiteSaleAt >= start))
        {
            var listing = listings.FirstOrDefault(l => l.Id == sale.ListingId);
            // A guest seller's guitar is not on the shop's marketplaces.
            if (listing == null || !string.IsNullOrEmpty(listing.SellerId) || IsCaseOrSupply(sale.GuitarName, listing.Price)) continue;
            yield return new($"{Kind}:website:{sale.Id}:{Day(ShopCalendar.DayOf(sale.SiteSaleAt!.Value))}",
                Title(sale.GuitarName, Website), $"/finances?txn={sale.Id}", Day(sale.Date), "Sold on the website", listing.Id);
        }
    }

    /// <summary>
    /// A sale the brief read in an email. When it could not be tied to one guitar, the task is to
    /// disable the right one. Null when there is nothing to do.
    /// </summary>
    public static TaskSeed? FromEmail(ShopSale sale)
    {
        if (sale.Result == ShopSaleResult.ByHand || IsCaseOrSupply(sale.Title, sale.Price)) return null;
        var marked = sale.Result == ShopSaleResult.Marked;
        return new($"{Kind}:{sale.Key}",
            marked ? Title(sale.Title, sale.Source) : $"Disable {Short(sale.Title)}: it sold on {Name(sale.Source)}",
            "/admin?tab=listings", Day(ShopCalendar.DayOf(sale.SoldAt)),
            $"Sold on {Name(sale.Source)}, order {sale.Reference}. " + (marked
                ? "Marked sold here from the email."
                : "The email did not match exactly one guitar for sale here, so nothing was marked sold."),
            marked ? sale.ListingId : null);
    }

    private static string Title(string guitar, string soldOn)
    {
        var others = Platforms.Where(p => p != soldOn).Select(Name).ToList();
        return $"Remove {Short(guitar)} from {string.Join(", ", others.SkipLast(1))} and {others[^1]}";
    }

    /// <summary>The title once Reverb is taken care of. Reverb is always named first. One the owner reworded is kept.</summary>
    public static string WithoutReverb(string title)
    {
        const string first = $" from {Reverb}, ";
        var at = title.LastIndexOf(first, StringComparison.Ordinal);
        return at < 0 ? title : $"{title[..at]} from {title[(at + first.Length)..]}";
    }

    private static string Name(string platform) => platform == "Gear Exchange" ? "Sweetwater Gear Exchange" : platform;

    private static string Short(string guitar)
    {
        guitar = guitar.Trim();
        return guitar.Length <= MaxGuitar ? guitar : guitar[..(MaxGuitar - 1)].TrimEnd() + "…";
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
