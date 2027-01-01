using System.Text.RegularExpressions;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

/// <summary>
/// Turns what the admin types into the lookup tool into Reverb catalog searches and orders
/// what comes back. Reverb needs every word to match, so a year or a color finds nothing.
/// </summary>
public static class GuitarSearch
{
    private const int MaxFallbacks = 4;

    private static readonly HashSet<string> GuitarCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "electric-guitars", "acoustic-guitars", "bass-guitars",
    };

    private static readonly Regex YearText = new(@"(?<![\w'])(19|20)\d{2}('?s)?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Primary searches all run and their results are merged: the text as typed, and again
    /// without its year when it has one. Fallbacks run one at a time until something is found:
    /// colors and filler removed, then a word at a time dropped off the end.
    /// </summary>
    public static (List<string> Primary, List<string> Fallbacks) BuildQueries(string text)
    {
        static string Squash(string s) => Regex.Replace(s, @"\s+", " ").Trim();

        var typed = Squash(text);
        var primary = new List<string>();
        var yearless = Squash(YearText.Replace(typed, " "));
        if (yearless.Length > 0) primary.Add(yearless);
        if (typed.Length > 0 && !primary.Contains(typed, StringComparer.OrdinalIgnoreCase)) primary.Add(typed);

        var fallbacks = new List<string>();
        var words = ProductMatcher.Clean(typed, null).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var count = words.Length; count > 0 && fallbacks.Count < MaxFallbacks; count--)
        {
            // One word of several ("Fender") is no longer the guitar that was asked for
            if (count == 1 && words.Length > 1) break;
            var query = string.Join(' ', words.Take(count));
            if (!primary.Contains(query, StringComparer.OrdinalIgnoreCase)) fallbacks.Add(query);
        }

        return (primary, fallbacks);
    }

    public static bool IsGuitar(CspResponse product) =>
        string.IsNullOrEmpty(product.RootCategorySlug)
            ? !ProductMatcher.IsAccessory(product.Title)
            : GuitarCategories.Contains(product.RootCategorySlug);

    /// <summary>
    /// Reverb's own order, except that a typed year puts the products made that year first and
    /// the ones from other years last.
    /// </summary>
    public static List<CspResponse> Rank(IEnumerable<CspResponse> products, string text)
    {
        var (years, _) = ListingFacts.FindYears(null, null, null, text, null);
        if (years is not { } typed) return products.ToList();

        return products.OrderBy(p => ProductYears(p.Title) switch
        {
            null => 1,
            { } made when typed.From >= made.From && typed.To <= made.To => 0,
            { } made when typed.To < made.From || typed.From > made.To => 2,
            _ => 1,
        }).ToList();
    }

    /// <summary>The years in a product's name: "1990 - 1997", "(2019 - Present)" or a trailing "2018".</summary>
    private static YearSpan? ProductYears(string title)
    {
        var range = ProductMatcher.YearRange.Match(title);
        var match = range.Success ? range : ProductMatcher.TrailingYear.Match(title.Trim());
        if (!match.Success) return null;

        var found = Regex.Matches(match.Value, @"\d{4}").Select(m => int.Parse(m.Value)).ToList();
        return new YearSpan(found[0], found.Count > 1 ? found[1] : range.Success ? DateTime.UtcNow.Year : found[0]);
    }
}
