using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class TrafficSourcesTests
{
    private const string Site = "lukesguitarshop.com";
    private static readonly DateTime Today = new(2026, 12, 10, 18, 30, 0, DateTimeKind.Utc);

    private static SiteVisitDay Row(string source, string day, long count) =>
        new() { Source = source, Day = day, Count = count };

    [Theory]
    [InlineData("tiktok", "tiktok")]
    [InlineData("TikTok", "tiktok")]
    [InlineData(" tt ", "tiktok")]
    [InlineData("ig", "instagram")]
    [InlineData("instagram", "instagram")]
    [InlineData("fb", "facebook")]
    [InlineData("shorts", "youtube")]
    [InlineData("youtube", "youtube")]
    public void A_tag_on_the_link_names_the_platform(string tag, string expected)
    {
        Assert.Equal(expected, TrafficSources.Classify(tag, null, null, Site));
    }

    [Fact]
    public void The_tag_wins_over_the_referrer()
    {
        Assert.Equal("tiktok", TrafficSources.Classify("tiktok", "https://l.instagram.com/", null, Site));
    }

    [Fact]
    public void An_unknown_plain_tag_is_kept_as_its_own_source()
    {
        Assert.Equal("flyer", TrafficSources.Classify("Flyer", null, null, Site));
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("two words")]
    [InlineData("direct")]
    [InlineData("everything_else")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void A_tag_that_is_not_a_plain_short_word_is_ignored(string tag)
    {
        Assert.Equal(TrafficSources.Direct, TrafficSources.Classify(tag, null, null, Site));
    }

    [Theory]
    [InlineData("https://www.tiktok.com/@lukesguitarshop", "tiktok")]
    [InlineData("https://l.instagram.com/?u=x", "instagram")]
    [InlineData("https://lm.facebook.com/l.php", "facebook")]
    [InlineData("https://m.youtube.com/shorts/abc", "youtube")]
    [InlineData("https://youtu.be/abc", "youtube")]
    [InlineData("https://www.google.com/", "google")]
    [InlineData("https://www.google.co.uk/search", "google")]
    [InlineData("https://reverb.com/shop/x", "reverb")]
    [InlineData("android-app://com.zhiliaoapp.musically/", "tiktok")]
    [InlineData("android-app://com.instagram.android/", "instagram")]
    [InlineData("https://www.thegearpage.net/board/", "thegearpage.net")]
    public void The_referring_page_names_the_source(string referrer, string expected)
    {
        Assert.Equal(expected, TrafficSources.Classify(null, referrer, null, Site));
    }

    [Theory]
    [InlineData("https://lukesguitarshop.com/listing/1")]
    [InlineData("https://www.lukesguitarshop.com/")]
    [InlineData("http://localhost:3000/")]
    [InlineData("android-app://com.some.unknown.app/")]
    [InlineData("not a url")]
    [InlineData("")]
    public void The_shops_own_pages_and_unreadable_referrers_count_as_direct(string referrer)
    {
        Assert.Equal(TrafficSources.Direct, TrafficSources.Classify(null, referrer, null, Site));
    }

    [Fact]
    public void A_site_that_only_looks_like_a_known_one_is_not_mistaken_for_it()
    {
        Assert.Equal("nottiktok.com", TrafficSources.Classify(null, "https://nottiktok.com/", null, Site));
    }

    [Fact]
    public void A_click_id_names_the_platform_only_when_the_referrer_does_not()
    {
        Assert.Equal("facebook", TrafficSources.Classify(null, null, "fbclid", Site));
        Assert.Equal("tiktok", TrafficSources.Classify(null, null, "ttclid", Site));
        Assert.Equal("instagram", TrafficSources.Classify(null, "https://l.instagram.com/", "fbclid", Site));
        Assert.Equal(TrafficSources.Direct, TrafficSources.Classify(null, null, "whatever", Site));
    }

    [Fact]
    public void Summary_totals_the_range_and_orders_sources_by_visits()
    {
        var rows = new[]
        {
            Row("tiktok", "2026-12-10", 5),
            Row("tiktok", "2026-12-08", 2),
            Row("instagram", "2026-12-10", 9),
            Row("direct", "2026-12-04", 1),   // first day of a 7-day range
            Row("direct", "2026-12-03", 50),  // before the range
        };

        var summary = TrafficSources.Summarize(rows, Today, days: 7);

        Assert.Equal(17, summary.Total);
        Assert.Equal(14, summary.Today);
        Assert.Equal(
            new[] { ("instagram", 9L), ("tiktok", 7L), ("direct", 1L) },
            summary.BySource.Select(s => (s.Source, s.Visits)));
    }

    [Fact]
    public void Summary_folds_the_tail_of_a_long_list_into_one_row()
    {
        var rows = Enumerable.Range(0, TrafficSources.MaxListed + 3)
            .Select(i => Row($"site{i:00}.com", "2026-12-10", 100 - i))
            .ToList();

        var summary = TrafficSources.Summarize(rows, Today, days: 7);

        Assert.Equal(TrafficSources.MaxListed + 1, summary.BySource.Count);
        var last = summary.BySource[^1];
        Assert.Equal(TrafficSources.EverythingElse, last.Source);
        Assert.Equal((100 - 12) + (100 - 13) + (100 - 14), last.Visits);
        Assert.Equal(summary.Total, summary.BySource.Sum(s => s.Visits));
    }

    [Theory]
    [InlineData("3f2b8c1e-9a4d-4e6f-b1c2-0d9e8f7a6b5c", true)]
    [InlineData("  3f2b8c1e9a4d4e6fb1c20d9e8f7a6b5c ", true)]
    [InlineData("short", false)]
    [InlineData("has spaces in the middle of it", false)]
    [InlineData("{\"$ne\":null}aaaaaaaaaaaa", false)]
    [InlineData(null, false)]
    public void A_visitor_id_is_only_kept_when_it_looks_like_one(string? raw, bool kept)
    {
        Assert.Equal(kept, TrafficSources.CleanVisitorId(raw) != null);
    }

    [Fact]
    public void The_attribution_window_is_thirty_days_back()
    {
        Assert.Equal(Today.AddDays(-30), TrafficSources.WindowStart(Today));
    }

    [Fact]
    public void A_range_starts_at_midnight_utc_on_its_first_day()
    {
        Assert.Equal(new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc), TrafficSources.RangeStartUtc(Today, 7));
    }

    [Theory]
    [InlineData("tiktok", true)]
    [InlineData("thegearpage.net", true)]
    [InlineData("Not A Key", false)]
    [InlineData("", false)]
    public void Only_plain_keys_are_looked_up_as_sources(string source, bool ok)
    {
        Assert.Equal(ok, TrafficSources.IsSourceKey(source));
    }
}
