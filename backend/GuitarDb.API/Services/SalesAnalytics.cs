using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

/// <summary>
/// Turns the finance transactions into "when and where do guitars sell" for the admin
/// analytics page. Pure, so the date arithmetic can be tested without a database.
///
/// A transaction's date is a calendar day stored as midnight UTC, so the weekday and
/// month are read from it as written. Trades count as sales; they simply carry no revenue.
/// </summary>
public static class SalesAnalytics
{
    /// <summary>Sales counted, and the money on those that have it recorded.</summary>
    public record Bucket(int Sales, decimal Revenue, decimal Profit)
    {
        public static readonly Bucket Empty = new(0, 0m, 0m);
        public decimal AverageProfit => Sales > 0 ? Math.Round(Profit / Sales, 2) : 0m;
    }

    /// <param name="Weekday">1 = Monday ... 7 = Sunday.</param>
    public record WeekdayRow(int Weekday, Bucket Totals);

    /// <param name="Month">1-12.</param>
    /// <param name="Occurrences">
    /// How many times this calendar month falls inside the period the data covers. A shop
    /// that opened in March has seen one fewer January than March, so months are compared
    /// on sales per occurrence, not on raw totals.
    /// </param>
    public record MonthRow(int Month, Bucket Totals, int Occurrences)
    {
        public decimal SalesPerYear => Occurrences > 0 ? Math.Round((decimal)Totals.Sales / Occurrences, 1) : 0m;
        public decimal ProfitPerYear => Occurrences > 0 ? Math.Round(Totals.Profit / Occurrences, 2) : 0m;
    }

    public record YearMonthRow(int Year, int Month, Bucket Totals);
    public record ChannelRow(string Channel, Bucket Totals);

    /// <param name="Min">Lowest sale price in the band.</param>
    /// <param name="Max">Upper limit, exclusive; null for the open-ended top band.</param>
    public record PriceBandRow(decimal Min, decimal? Max, Bucket Totals)
    {
        /// <summary>Profit as a share of revenue, 0-100.</summary>
        public decimal Margin => Totals.Revenue > 0 ? Math.Round(Totals.Profit / Totals.Revenue * 100, 1) : 0m;
    }

    public record Summary(
        IReadOnlyList<int> Years,
        Bucket Totals,
        decimal AverageSalePrice,
        IReadOnlyList<WeekdayRow> ByWeekday,
        IReadOnlyList<MonthRow> ByMonth,
        IReadOnlyList<YearMonthRow> ByYearMonth,
        IReadOnlyList<ChannelRow> ByChannel,
        IReadOnlyList<PriceBandRow> ByPriceBand);

    public const string TradeChannel = "Trade";
    public const string UnknownChannel = "Not recorded";

    private static readonly decimal[] PriceBandStarts = { 0m, 500m, 1000m, 1500m, 2000m, 3000m };

    /// <param name="year">Only this calendar year; null for everything on record.</param>
    public static Summary Summarize(IEnumerable<Transaction> transactions, int? year, DateTime utcNow)
    {
        var all = transactions.ToList();
        var years = all.Select(t => t.Date.Year).Distinct().OrderBy(y => y).ToList();
        var inScope = year.HasValue ? all.Where(t => t.Date.Year == year.Value).ToList() : all;

        var priced = inScope.Where(t => t.Revenue is > 0).ToList();

        var byWeekday = Enumerable.Range(1, 7)
            .Select(day => new WeekdayRow(day, Total(inScope.Where(t => IsoWeekday(t.Date) == day))))
            .ToList();

        var occurrences = MonthOccurrences(inScope, year, utcNow);
        var byMonth = Enumerable.Range(1, 12)
            .Select(month => new MonthRow(month, Total(inScope.Where(t => t.Date.Month == month)), occurrences[month - 1]))
            .ToList();

        var byYearMonth = inScope
            .GroupBy(t => (t.Date.Year, t.Date.Month))
            .OrderBy(g => g.Key.Year).ThenBy(g => g.Key.Month)
            .Select(g => new YearMonthRow(g.Key.Year, g.Key.Month, Total(g)))
            .ToList();

        var byChannel = inScope
            .GroupBy(Channel, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ChannelRow(g.Key, Total(g)))
            .OrderByDescending(c => c.Totals.Sales)
            .ThenBy(c => c.Channel, StringComparer.Ordinal)
            .ToList();

        var byPriceBand = PriceBandStarts
            .Select((min, i) =>
            {
                decimal? max = i + 1 < PriceBandStarts.Length ? PriceBandStarts[i + 1] : null;
                return new PriceBandRow(min, max,
                    Total(priced.Where(t => t.Revenue >= min && (max == null || t.Revenue < max))));
            })
            .ToList();

        return new Summary(
            Years: years,
            Totals: Total(inScope),
            AverageSalePrice: priced.Count > 0 ? Math.Round(priced.Sum(t => t.Revenue!.Value) / priced.Count, 2) : 0m,
            ByWeekday: byWeekday,
            ByMonth: byMonth,
            ByYearMonth: byYearMonth,
            ByChannel: byChannel,
            ByPriceBand: byPriceBand);
    }

    private static Bucket Total(IEnumerable<Transaction> rows)
    {
        var list = rows as ICollection<Transaction> ?? rows.ToList();
        return new Bucket(list.Count, list.Sum(t => t.Revenue ?? 0m), list.Sum(t => t.Profit ?? 0m));
    }

    /// <summary>Monday = 1 ... Sunday = 7.</summary>
    public static int IsoWeekday(DateTime date) => date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;

    private static string Channel(Transaction t)
    {
        if (string.Equals(t.TransactionType, "traded", StringComparison.OrdinalIgnoreCase)) return TradeChannel;
        return string.IsNullOrWhiteSpace(t.SoldVia) ? UnknownChannel : t.SoldVia.Trim();
    }

    /// <summary>
    /// For each calendar month, how many times it falls between the first sale in scope
    /// and now (or the end of the chosen year, if that has passed).
    /// </summary>
    private static int[] MonthOccurrences(IReadOnlyCollection<Transaction> inScope, int? year, DateTime utcNow)
    {
        var counts = new int[12];
        if (inScope.Count == 0) return counts;

        var first = inScope.Min(t => t.Date);
        var last = inScope.Max(t => t.Date);
        var end = year.HasValue && year.Value < utcNow.Year ? new DateTime(year.Value, 12, 1) : utcNow;
        // A sale dated ahead of today still belongs to a month that has to be counted.
        if (last > end) end = last;

        for (var month = new DateTime(first.Year, first.Month, 1);
             month <= new DateTime(end.Year, end.Month, 1);
             month = month.AddMonths(1))
        {
            counts[month.Month - 1]++;
        }
        return counts;
    }
}
