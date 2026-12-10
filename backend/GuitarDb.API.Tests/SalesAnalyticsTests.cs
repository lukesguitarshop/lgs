using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class SalesAnalyticsTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 18, 30, 0, DateTimeKind.Utc);

    private static Transaction Sale(string date, decimal? revenue = null, decimal? profit = null,
        string? via = "Reverb", string type = "sold") =>
        new()
        {
            Date = DateTime.SpecifyKind(DateTime.Parse(date), DateTimeKind.Utc),
            Revenue = revenue,
            Profit = profit,
            SoldVia = via,
            TransactionType = type
        };

    [Fact]
    public void Weekdays_run_monday_to_sunday_and_read_the_date_as_written()
    {
        // 2026-12-07 is a Monday, 2026-12-13 a Sunday.
        var rows = new[] { Sale("2026-12-07", 1000, 200), Sale("2026-12-07", 500, 50), Sale("2026-12-13", 800, 100) };

        var summary = SalesAnalytics.Summarize(rows, null, Now);

        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, summary.ByWeekday.Select(w => w.Weekday));
        Assert.Equal(new SalesAnalytics.Bucket(2, 1500, 250), summary.ByWeekday[0].Totals);
        Assert.Equal(125, summary.ByWeekday[0].Totals.AverageProfit);
        Assert.Equal(1, summary.ByWeekday[6].Totals.Sales);
        Assert.Equal(0, summary.ByWeekday[2].Totals.Sales);
    }

    [Fact]
    public void Months_are_compared_per_occurrence_not_on_raw_totals()
    {
        // Data starts Nov 2025; "now" is Dec 2026. November and December have each
        // happened twice, every other month once.
        var rows = new[]
        {
            Sale("2025-11-03"), Sale("2025-11-20"), Sale("2026-11-05"), Sale("2026-11-09"),
            Sale("2026-06-01"), Sale("2026-06-02"), Sale("2026-06-03"),
        };

        var summary = SalesAnalytics.Summarize(rows, null, Now);

        var november = summary.ByMonth[10];
        var june = summary.ByMonth[5];
        Assert.Equal(2, november.Occurrences);
        Assert.Equal(2.0m, november.SalesPerYear);
        Assert.Equal(1, june.Occurrences);
        Assert.Equal(3.0m, june.SalesPerYear);
        Assert.Equal(2, summary.ByMonth[11].Occurrences);
        Assert.Equal(0m, summary.ByMonth[11].SalesPerYear);
    }

    [Fact]
    public void A_single_year_only_counts_that_year_and_stops_at_december()
    {
        var rows = new[] { Sale("2025-03-10", 900, 100), Sale("2025-08-01", 700, 50), Sale("2026-08-01", 5000, 999) };

        var summary = SalesAnalytics.Summarize(rows, 2025, Now);

        Assert.Equal(new[] { 2025, 2026 }, summary.Years);
        Assert.Equal(new SalesAnalytics.Bucket(2, 1600, 150), summary.Totals);
        Assert.Equal(800, summary.AverageSalePrice);
        // March through December 2025, once each; January and February never.
        Assert.Equal(new[] { 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1 }, summary.ByMonth.Select(m => m.Occurrences));
        Assert.Equal(new[] { (2025, 3), (2025, 8) }, summary.ByYearMonth.Select(m => (m.Year, m.Month)));
    }

    [Fact]
    public void The_current_year_stops_at_the_current_month()
    {
        var summary = SalesAnalytics.Summarize(new[] { Sale("2026-10-01") }, 2026, new DateTime(2026, 11, 15));

        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0 }, summary.ByMonth.Select(m => m.Occurrences));
    }

    [Fact]
    public void Channels_group_sold_via_and_set_trades_apart()
    {
        var rows = new[]
        {
            Sale("2026-01-05", 1000, 100, "Reverb"), Sale("2026-01-06", 1000, 300, "reverb "),
            Sale("2026-01-07", 400, 80, "Cash"), Sale("2026-01-08", null, null, null, "traded"),
            Sale("2026-01-09", 300, 10, null),
        };

        var summary = SalesAnalytics.Summarize(rows, null, Now);

        Assert.Equal(
            new[] { ("Reverb", 2), ("Cash", 1), (SalesAnalytics.UnknownChannel, 1), (SalesAnalytics.TradeChannel, 1) },
            summary.ByChannel.Select(c => (c.Channel, c.Totals.Sales)));
        Assert.Equal(200, summary.ByChannel[0].Totals.AverageProfit);
    }

    [Fact]
    public void Price_bands_take_priced_sales_only_and_include_their_lower_edge()
    {
        var rows = new[]
        {
            Sale("2026-01-05", 499.99m, 50), Sale("2026-01-06", 500, 100), Sale("2026-01-07", 3000, 600),
            Sale("2026-01-08", 9000, 900), Sale("2026-01-09", null, null, null, "traded"), Sale("2026-01-10", 0, 0),
        };

        var summary = SalesAnalytics.Summarize(rows, null, Now);

        Assert.Equal(new[] { 1, 1, 0, 0, 0, 2 }, summary.ByPriceBand.Select(b => b.Totals.Sales));
        Assert.Null(summary.ByPriceBand[^1].Max);
        Assert.Equal(12.5m, summary.ByPriceBand[^1].Margin);
        Assert.Equal(20m, summary.ByPriceBand[1].Margin);
        Assert.Equal(6, summary.Totals.Sales);
    }

    [Fact]
    public void Nothing_on_record_gives_empty_rows_not_an_error()
    {
        var summary = SalesAnalytics.Summarize(Array.Empty<Transaction>(), null, Now);

        Assert.Empty(summary.Years);
        Assert.Equal(0, summary.Totals.Sales);
        Assert.Equal(7, summary.ByWeekday.Count);
        Assert.Equal(12, summary.ByMonth.Count);
        Assert.All(summary.ByMonth, m => Assert.Equal(0m, m.SalesPerYear));
    }
}
