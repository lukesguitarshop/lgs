using System.Text.RegularExpressions;

namespace GuitarDb.API.Services;

/// <summary>
/// Spots listings that sell a part rather than a guitar - a neck on its own, or pickups -
/// so the deal finders can leave them out. A neck priced against whole-guitar sales looks
/// like a huge deal and isn't one.
/// <para>
/// It only says "part" when the listing says so plainly. Anything unclear is kept: a part
/// that slips through costs a glance, a guitar thrown out is a deal never seen.
/// </para>
/// </summary>
public static class PartsListingDetector
{
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.Compiled;

    private const string PartNoun = @"(neck|pickups?|pickup\s+set|humbuckers?)";

    /// <summary>
    /// What "... only" can follow. Never a single "pickup": "local pickup only" is about
    /// collecting the guitar, and "humbucker only" describes a pickup position.
    /// </summary>
    private const string OnlyNoun = @"(neck|pickups|pickup\s+set)";

    /// <summary>"Sale is for local pickup" - collection, not a part.</summary>
    private static readonly Regex Collection = new(@"\b(local|store|person|free|curbside|porch)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A name that says a whole instrument is there, whatever it ends on.</summary>
    private static readonly Regex WholeGuitar = new(@"\b(body|parts?\s?caster|guitar)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Words that make "neck" a feature of a guitar: "maple neck", "fat neck", "50s neck".</summary>
    private const string NeckDescriptor =
        @"(maple|rosewood|ebony|mahogany|walnut|wenge|pau|ferro|roasted|torrefied|flamed?|figured|quilted|birdseye|quartersawn|" +
        @"one[- ]piece|1[- ]piece|3[- ]piece|5[- ]piece|piece|set|glued|bolt|bolt[- ]on|thru|through|fat|big|thick|chunky|slim|thin|" +
        @"skinny|thinner|thicker|slimmer|fatter|bigger|smaller|chunkier|wider|baseball|bat|soft|hard|rounded|round|profile|shape|shaped|taper|carve|carved|v|c|d|u|" +
        @"repaired|broken|cracked|straight|great|nice|amazing|best|comfortable|fast|new|replaced|replacement|" +
        @"satin|gloss|nitro|finished|unfinished|bound|unbound|scalloped|wide|narrow|long|short|scale|single|double|twin|" +
        @"the|a|its|it's|and|with|w|'?\d\ds|'?\d\d)";

    /// <summary>"neck only", "pickups only" - in a title, wherever it sits.</summary>
    private static readonly Regex OnlyInTitle = new($@"\b{OnlyNoun}\s+only\b", Opts);

    /// <summary>
    /// The same in running text, where it has to end the thought: "Neck only." counts,
    /// "the neck only has a few dings" doesn't.
    /// </summary>
    private static readonly Regex OnlyInText = new($@"\b{OnlyNoun}\s+only\s*([.,;:!)\]\-–—]|$)", Opts);

    /// <summary>"This listing is for a 1998 Stratocaster neck", "selling a set of Burstbucker pickups".</summary>
    private static readonly Regex SaleIsForPart = new(
        @"\b(listing|sale|auction|offering|selling|for\s+sale|up\s+for\s+(sale|grabs)|you\s+are\s+(buying|bidding\s+on)|you're\s+(buying|bidding\s+on))\b" +
        @"[\s:,-]*((is|are|here)\s+)?(for\s+)?((just|only)\s+)?((a|an|the|one|two|my|this|these)\s+)?((set|pair)\s+of\s+)?" +
        @"(?<between>((?!(with|w/|and|has|having|featuring|plus|that|which|whose|because|since|as|to|i|i'm|im|due|so|it|but|if|when)\b)[\w'’""./-]+\s+){0,6}?)" +
        $@"(?<noun>{PartNoun})\b" +
        @"(?=\s*([.,;:!)(\]\-–—]|$|from\b|off\b|for\b|only\b|pulled\b|taken\b|removed\b|set\b|w/|with\b))",
        Opts);

    /// <summary>The seller saying outright that the rest of the guitar isn't there.</summary>
    private static readonly Regex NotAWholeGuitar = new(
        @"\bnot\s+a\s+(complete|full|whole)\s+guitar\b|" +
        @"\bbody\s+(is\s+)?not\s+included\b|" +
        @"\b(does\s+not|doesn't|will\s+not|won't)\s+(include|come\s+with)\s+(a\s+|the\s+)?body\b|" +
        @"\b(no|without(\s+a|\s+the)?)\s+body\s*([.,;:!)\]]|$|included\b)|" +
        @"\bjust\s+the\s+(neck|pickups?)\s*([.,;:!)\]]|$)",
        Opts);

    /// <summary>"Fender Stratocaster Neck 1998", "Gibson Les Paul neck w/ tuners" - a title that ends on the neck.</summary>
    private static readonly Regex TitleEndsOnNeck = new(
        @"(?<before>[\w'’./-]+)\s+neck(\s+((w/|with|and|&|\+)\s*)?(tuners?|tuning\s+(machines|pegs|keys)|plate|nut|hardware|frets))*" +
        @"[\s,;:|/-]*(\(?\b(19|20)\d\d\b\)?)?[\s.!]*$",
        Opts);

    /// <summary>Titles that name the part and nothing else could mean a guitar.</summary>
    private static readonly Regex PartNamedInTitle = new(
        @"\b(loaded|replacement|stripped|bare|complete)\s+neck\b|\b(loaded\s+body|body\s+only|husk)\b|\bpickup\s+set\b|\b(set|pair)\s+of\s+([\w'’./-]+\s+){0,6}(pickups|humbuckers)\b|\bhumbucker\s+set\b",
        Opts);

    /// <summary>"Fender Telecaster Vintage Noiseless Bridge Pickup NOS" - a title that ends on one pickup.</summary>
    private static readonly Regex TitleEndsOnOnePickup = new(
        @"\b(bridge|neck|middle)\s+(position\s+)?pickup(\s+(nos|new|used|\(?(19|20)\d\d\)?))*[\s.!]*$", Opts);

    /// <summary>Where a title's name ends and its list of colours and features begins.</summary>
    private static readonly Regex TitleBreak = new(@"\s[-–—|]\s|[,(\[]", Opts);

    /// <summary>Earlier in a title, these mean the part comes with a guitar: "Les Paul w/ Lollar pickup set".</summary>
    private static readonly Regex ComesWith = new(@"(\b(with|w|has|having|featuring|upgraded|loaded\s+with|and)\b|w/|&|\+)", Opts);

    /// <summary>
    /// True when the listing plainly sells only a neck or only pickups. The title is read
    /// first, then the description (HTML is fine); a listing with no description is judged
    /// on its title alone.
    /// </summary>
    public static bool IsPartOnly(string? title, string? description)
    {
        title = title?.Trim();
        if (!string.IsNullOrEmpty(title))
        {
            if (OnlyInTitle.IsMatch(title) || NotAWholeGuitar.IsMatch(title)) return true;

            var named = PartNamedInTitle.Match(title);
            if (named.Success && !ComesWith.IsMatch(title[..named.Index])) return true;

            var pickup = TitleEndsOnOnePickup.Match(title);
            if (pickup.Success && !ComesWith.IsMatch(title[..pickup.Index])) return true;

            // Only the name counts - "Partscaster - genuine 1998 Fender neck" is a guitar
            // listing its features, "Stratocaster Neck 2008 - Rosewood" is a neck.
            var name = TitleBreak.Split(title)[0];
            var ends = TitleEndsOnNeck.Match(name);
            if (ends.Success
                && !WholeGuitar.IsMatch(name)
                && !IsNeckDescriptor(ends.Groups["before"].Value)
                && !ComesWith.IsMatch(name[..ends.Index]))
                return true;
        }

        var text = RepairDetector.HtmlToText(description);
        if (string.IsNullOrWhiteSpace(text)) return false;

        foreach (var sentence in Regex.Split(text, @"(?<=[.!?])\s+|\n+"))
        {
            var s = sentence.Trim();
            if (s.Length == 0) continue;

            if (OnlyInText.IsMatch(s) || NotAWholeGuitar.IsMatch(s)) return true;

            foreach (Match match in SaleIsForPart.Matches(s))
            {
                // "Selling my Les Paul with the fat neck" is a guitar; the words before
                // the part have to name it, not describe it.
                var words = match.Groups["between"].Value
                    .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var isNeck = match.Groups["noun"].Value.StartsWith("neck", StringComparison.OrdinalIgnoreCase);
                if (isNeck && words.Length > 0 && IsNeckDescriptor(words[^1])) continue;

                // One "pickup" is usually how the buyer gets the guitar
                var between = match.Groups["between"].Value;
                var onePickup = match.Groups["noun"].Value.Equals("pickup", StringComparison.OrdinalIgnoreCase);
                if (onePickup && (words.Length == 0 || Collection.IsMatch(between))) continue;
                return true;
            }
        }

        return false;
    }

    private static bool IsNeckDescriptor(string word) =>
        Regex.IsMatch(word.Trim('"', '\'', '’', '.', ',', '-', '/'), $"^{NeckDescriptor}$", RegexOptions.IgnoreCase);
}
