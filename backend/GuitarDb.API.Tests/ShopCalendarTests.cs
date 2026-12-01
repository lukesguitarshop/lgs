using GuitarDb.API.Services;
using Xunit;

namespace GuitarDb.API.Tests;

public class ShopCalendarTests
{
    [Fact]
    public void EveningSaleStaysOnTheShopsDay()
    {
        // 9:30 PM Eastern on Dec 1 is already Dec 2 in UTC.
        var utc = new DateTime(2026, 12, 2, 2, 30, 0, DateTimeKind.Utc);

        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), ShopCalendar.DayOf(utc));
    }

    [Fact]
    public void DaytimeSaleKeepsItsDay()
    {
        var utc = new DateTime(2026, 7, 4, 18, 0, 0, DateTimeKind.Utc);

        var day = ShopCalendar.DayOf(utc);

        Assert.Equal(new DateTime(2026, 7, 4, 0, 0, 0, DateTimeKind.Utc), day);
        Assert.Equal(DateTimeKind.Utc, day.Kind);
    }
}
