namespace GuitarDb.API.Services;

/// <summary>
/// Finance transactions carry a calendar day stored as midnight UTC, and the
/// admin shows that day as-is. Stamping one with the raw UTC instant puts an
/// evening sale on the next day, so the day is taken in the shop's time zone.
/// </summary>
public static class ShopCalendar
{
    private const string ShopTimeZoneId = "America/New_York";

    /// <summary>The shop-local calendar day of a UTC instant, as midnight UTC.</summary>
    public static DateTime DayOf(DateTime utc)
    {
        var local = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc;
        try
        {
            local = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(local, DateTimeKind.Utc),
                TimeZoneInfo.FindSystemTimeZoneById(ShopTimeZoneId));
        }
        catch (TimeZoneNotFoundException)
        {
            // Fall back to the UTC day rather than fail a sale's bookkeeping.
        }

        return DateTime.SpecifyKind(local.Date, DateTimeKind.Utc);
    }

    /// <summary>Today's shop-local calendar day, as midnight UTC.</summary>
    public static DateTime Today() => DayOf(DateTime.UtcNow);
}
