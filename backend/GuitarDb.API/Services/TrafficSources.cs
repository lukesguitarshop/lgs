using System.Text.RegularExpressions;
using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

/// <summary>
/// Works out where a visit came from, and sums visits by source for the admin analytics
/// page. Pure, so the rules can be tested without a request or a database.
///
/// A source is a short lowercase key: a platform this file knows ("tiktok"), a tag the
/// link carried that it doesn't ("newsletter"), another website's host ("reddit.com"),
/// or <see cref="Direct"/> when there is nothing to go on.
/// </summary>
public static partial class TrafficSources
{
    public const string Direct = "direct";

    /// <summary>How many sources the page lists before the rest are folded into one row.</summary>
    public const int MaxListed = 12;

    public const string EverythingElse = "everything_else";

    // What a link can say in ?from= (or utm_source / ref), and the platform it means.
    private static readonly Dictionary<string, string> TagAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tiktok"] = "tiktok", ["tt"] = "tiktok", ["tik-tok"] = "tiktok", ["tik_tok"] = "tiktok",
        ["instagram"] = "instagram", ["ig"] = "instagram", ["insta"] = "instagram",
        ["facebook"] = "facebook", ["fb"] = "facebook", ["meta"] = "facebook",
        ["youtube"] = "youtube", ["yt"] = "youtube", ["shorts"] = "youtube",
        ["youtube-shorts"] = "youtube", ["youtube_shorts"] = "youtube", ["youtubeshorts"] = "youtube",
        ["google"] = "google",
        ["reverb"] = "reverb",
        ["twitter"] = "x", ["x"] = "x",
        ["email"] = "email", ["newsletter"] = "email",
    };

    // Referring sites, matched on the host itself or any subdomain of it.
    private static readonly (string Domain, string Source)[] ReferrerDomains =
    {
        ("tiktok.com", "tiktok"),
        ("instagram.com", "instagram"),
        ("facebook.com", "facebook"), ("fb.com", "facebook"), ("fb.me", "facebook"), ("messenger.com", "facebook"),
        ("youtube.com", "youtube"), ("youtu.be", "youtube"),
        ("reverb.com", "reverb"),
        ("twitter.com", "x"), ("x.com", "x"), ("t.co", "x"),
        ("bing.com", "bing"),
        ("duckduckgo.com", "duckduckgo"),
        ("reddit.com", "reddit"),
        ("pinterest.com", "pinterest"),
    };

    // Android apps name themselves in the referrer as android-app://<package>.
    private static readonly Dictionary<string, string> AndroidApps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["com.zhiliaoapp.musically"] = "tiktok", ["com.ss.android.ugc.trill"] = "tiktok",
        ["com.instagram.android"] = "instagram",
        ["com.facebook.katana"] = "facebook", ["com.facebook.lite"] = "facebook", ["com.facebook.orca"] = "facebook",
        ["com.google.android.youtube"] = "youtube",
        ["com.google.android.googlequicksearchbox"] = "google", ["com.google.android.gm"] = "email",
        ["com.reddit.frontpage"] = "reddit",
        ["com.twitter.android"] = "x",
    };

    // Ad and share click ids the platforms append to links on their own.
    private static readonly Dictionary<string, string> ClickIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ttclid"] = "tiktok",
        ["fbclid"] = "facebook",
        ["gclid"] = "google",
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,39}$")]
    private static partial Regex SafeKey();

    [GeneratedRegex("^[A-Za-z0-9-]{16,64}$")]
    private static partial Regex SafeVisitorId();

    /// <summary>How long after an arrival a sign-up or order still counts as coming from it.</summary>
    public const int AttributionWindowDays = 30;

    public static DateTime WindowStart(DateTime utcNow) => utcNow.AddDays(-AttributionWindowDays);

    /// <summary>The browser's own random id, or null when it isn't one.</summary>
    public static string? CleanVisitorId(string? visitorId)
    {
        var value = visitorId?.Trim();
        return value != null && SafeVisitorId().IsMatch(value) ? value : null;
    }

    /// <summary>Whether <paramref name="source"/> is a key this class could have produced.</summary>
    public static bool IsSourceKey(string? source) => source != null && SafeKey().IsMatch(source);

    /// <summary>The first moment of a range of <paramref name="days"/> days ending today (UTC).</summary>
    public static DateTime RangeStartUtc(DateTime utcNow, int days) =>
        DateTime.SpecifyKind(utcNow.Date.AddDays(-(days - 1)), DateTimeKind.Utc);

    /// <summary>
    /// The source of one visit. The link's own tag is trusted first, since apps such as
    /// TikTok often hide the page the visitor came from; then the referring page; then a
    /// click id. A referrer from the shop's own site says nothing and is ignored.
    /// </summary>
    /// <param name="tag">The value of ?from=, utm_source or ref on the landing address.</param>
    /// <param name="referrer">The browser's document.referrer.</param>
    /// <param name="clickId">The name of a click id parameter found on the address, e.g. "fbclid".</param>
    /// <param name="siteHost">The shop's own host, e.g. "lukesguitarshop.com".</param>
    public static string Classify(string? tag, string? referrer, string? clickId, string? siteHost)
    {
        var fromTag = FromTag(tag);
        if (fromTag != null) return fromTag;

        var fromReferrer = FromReferrer(referrer, siteHost);

        // Instagram links carry Facebook's click id, so the id only names Facebook when
        // the referrer doesn't already name something.
        if (fromReferrer != null) return fromReferrer;

        if (!string.IsNullOrWhiteSpace(clickId) && ClickIds.TryGetValue(clickId.Trim(), out var fromClick))
            return fromClick;

        return Direct;
    }

    private static string? FromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var value = tag.Trim().ToLowerInvariant();
        if (TagAliases.TryGetValue(value, out var known)) return known;

        // A tag this file doesn't know is kept as written ("flyer", "podcast"), as long
        // as it is a plain short word and not something pasted in to clutter the page.
        return SafeKey().IsMatch(value) && value != Direct && value != EverythingElse ? value : null;
    }

    private static string? FromReferrer(string? referrer, string? siteHost)
    {
        if (string.IsNullOrWhiteSpace(referrer)) return null;
        if (!Uri.TryCreate(referrer.Trim(), UriKind.Absolute, out var uri)) return null;

        var host = StripWww(uri.Host.ToLowerInvariant());
        if (host.Length == 0) return null;

        if (uri.Scheme == "android-app")
            return AndroidApps.TryGetValue(host, out var app) ? app : null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;

        if (IsOwnSite(host, siteHost)) return null;

        foreach (var (domain, source) in ReferrerDomains)
        {
            if (host == domain || host.EndsWith("." + domain, StringComparison.Ordinal)) return source;
        }

        // google.com, google.co.uk, news.google.com ...
        if (host.Split('.').Contains("google")) return "google";
        if (host.Contains("yahoo.")) return "yahoo";

        return SafeKey().IsMatch(host) && host.Contains('.') ? host : null;
    }

    private static bool IsOwnSite(string host, string? siteHost)
    {
        if (host == "localhost") return true;
        if (string.IsNullOrWhiteSpace(siteHost)) return false;
        var own = StripWww(siteHost.Trim().ToLowerInvariant());
        return host == own || host.EndsWith("." + own, StringComparison.Ordinal);
    }

    private static string StripWww(string host) => host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;

    public record SourceVisits(string Source, long Visits);
    public record Summary(long Total, long Today, IReadOnlyList<SourceVisits> BySource);

    /// <summary>
    /// Visits per source over a range of <paramref name="days"/> days ending today (UTC),
    /// most visits first. Past <see cref="MaxListed"/> sources the tail becomes one
    /// <see cref="EverythingElse"/> row, so a long list of one-off sites stays readable.
    /// </summary>
    public static Summary Summarize(IEnumerable<SiteVisitDay> rows, DateTime utcNow, int days)
    {
        var today = ViewAnalytics.DayKey(utcNow);
        var rangeStart = ViewAnalytics.RangeStart(utcNow, days);

        var inRange = rows
            .Where(r => string.CompareOrdinal(r.Day, rangeStart) >= 0 && string.CompareOrdinal(r.Day, today) <= 0)
            .ToList();

        var bySource = inRange
            .GroupBy(r => r.Source)
            .Select(g => new SourceVisits(g.Key, g.Sum(r => r.Count)))
            .Where(s => s.Visits > 0)
            .OrderByDescending(s => s.Visits)
            .ThenBy(s => s.Source, StringComparer.Ordinal)
            .ToList();

        if (bySource.Count > MaxListed)
        {
            var rest = bySource.Skip(MaxListed).Sum(s => s.Visits);
            bySource = bySource.Take(MaxListed).Append(new SourceVisits(EverythingElse, rest)).ToList();
        }

        return new Summary(
            Total: inRange.Sum(r => r.Count),
            Today: inRange.Where(r => r.Day == today).Sum(r => r.Count),
            BySource: bySource);
    }
}
