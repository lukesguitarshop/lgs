using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class EbayOrderTests
{
    private static readonly DateTime Now = new(2027, 1, 1, 17, 0, 0, DateTimeKind.Utc);
    private const string Number = "16-00000-00001";
    private const string Listing = "6af73800ca3db6b2d8da6f22";
    private const string Guitar = "PRS SE Standard 24 2019 - Translucent Blue";

    private static EbayOrderRow Row(string number = Number, string title = Guitar) =>
        new(number, title, 1, new DateOnly(2026, 12, 12), 549m);

    private static EbayOrder Order(string number = Number, string title = Guitar, string? listing = null, decimal refunded = 0) => new()
    {
        OrderNumber = number, Title = title, SoldOn = new(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc), Price = 549m, ListingId = listing, Refunded = refunded
    };

    private static Transaction Sold(string id, string name = Guitar, string? listing = null, string via = "eBay") => new()
    {
        Id = id, GuitarName = name, ListingId = listing, TransactionType = "sold", SoldVia = via, Revenue = 500m
    };

    private static ShopSale Emailed(string number = Number, string? listing = null) => new()
    {
        Key = "ebay:" + number, Source = "eBay", Reference = number, Title = "PRS SE Standard 24", Price = 549m, ListingId = listing,
        // 9 PM on December 12 in Ohio.
        SoldAt = new(2026, 12, 13, 2, 0, 0, DateTimeKind.Utc), Email = "https://mail.google.com/mail/#all/1"
    };

    // ---- Reading a row ----

    [Fact]
    public void A_row_becomes_an_order()
    {
        var order = EbayOrderRules.Read(Row() with { CustomLabel = Listing, ItemNumber = "147000000001", Carrier = "UPS", Tracking = "1Z0000000000000001" }, Now)!;

        Assert.Equal(Number, order.OrderNumber);
        Assert.Equal(new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc), order.SoldOn);
        Assert.Equal(Listing, order.ListingId);
        Assert.Equal("1Z0000000000000001", order.Tracking);
    }

    [Theory]
    [InlineData("131", Guitar)]
    [InlineData("", Guitar)]
    [InlineData(Number, " ")]
    public void A_row_without_an_order_number_or_a_title_is_skipped(string number, string title) =>
        Assert.Null(EbayOrderRules.Read(Row(number, title), Now));

    [Fact]
    public void Nonsense_is_skipped_or_left_blank()
    {
        Assert.Null(EbayOrderRules.Read(Row() with { Price = -1 }, Now));
        Assert.Null(EbayOrderRules.Read(Row() with { SoldOn = new DateOnly(2030, 1, 1) }, Now));
        var order = EbayOrderRules.Read(Row() with { CustomLabel = "shelf 3", ItemNumber = "javascript:", Tracking = "<b>", Refunded = 9999 }, Now)!;
        Assert.Null(order.ListingId);
        Assert.Null(order.ItemNumber);
        Assert.Null(order.Tracking);
        Assert.Equal(549m, order.Refunded);
    }

    // ---- Emails and report together ----

    [Fact]
    public void An_order_in_both_is_listed_once_with_the_emails_link()
    {
        var view = Assert.Single(EbayOrderRules.Combine([Order()], [Emailed()], []));
        Assert.Equal(Guitar, view.Title);
        Assert.NotNull(view.Email);
    }

    [Fact]
    public void An_emailed_order_shows_before_any_report_has_it()
    {
        var view = Assert.Single(EbayOrderRules.Combine([], [Emailed(listing: Listing)], [Sold("a", listing: Listing)]));
        Assert.Equal(new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc), view.SoldOn);
        Assert.Equal(EbayOrderStatus.ToShip, view.Status);
        Assert.Equal("a", view.TransactionId);
        Assert.Equal(500m, view.Payout);
    }

    [Fact]
    public void Tracking_saved_in_finances_means_it_shipped()
    {
        var row = Sold("a", listing: Listing);
        (row.TrackingCarrier, row.TrackingNumber) = ("UPS", "1Z0000000000000001");
        var view = Assert.Single(EbayOrderRules.Combine([], [Emailed(listing: Listing)], [row]));
        Assert.Equal(EbayOrderStatus.Shipped, view.Status);
        Assert.Equal("UPS", view.TrackingCarrier);
    }

    [Fact]
    public void Other_marketplaces_emails_are_left_out()
    {
        var sale = Emailed();
        sale.Source = "Gear Exchange";
        Assert.Empty(EbayOrderRules.Combine([], [sale], []));
    }

    [Theory]
    [InlineData(549, EbayOrderStatus.Refunded)]
    [InlineData(400, EbayOrderStatus.PartlyRefunded)]
    [InlineData(0, EbayOrderStatus.ToShip)]
    public void A_refund_shows(int refunded, string status) =>
        Assert.Equal(status, Assert.Single(EbayOrderRules.Combine([Order(refunded: refunded)], [], [])).Status);

    // ---- The row in Finances ----

    [Fact]
    public void The_listing_settles_which_row_it_is()
    {
        var view = Assert.Single(EbayOrderRules.Combine([Order(listing: Listing)], [], [Sold("other"), Sold("mine", "Renamed", Listing)]));
        Assert.Equal("mine", view.TransactionId);
    }

    [Fact]
    public void Without_a_listing_one_clear_name_is_enough_and_two_are_not()
    {
        Assert.Equal("a", Assert.Single(EbayOrderRules.Combine([Order()], [], [Sold("a")])).TransactionId);
        Assert.Null(Assert.Single(EbayOrderRules.Combine([Order()], [], [Sold("a"), Sold("b")])).TransactionId);
        Assert.All(EbayOrderRules.Combine([Order(), Order("16-00000-00002")], [], [Sold("a")]), v => Assert.Null(v.TransactionId));
    }

    [Fact]
    public void A_guitar_sold_elsewhere_or_refunded_is_not_linked()
    {
        Assert.Null(Assert.Single(EbayOrderRules.Combine([Order()], [], [Sold("a", via: "Reverb")])).TransactionId);
        Assert.Null(Assert.Single(EbayOrderRules.Combine([Order(refunded: 549)], [], [Sold("a")])).TransactionId);
    }
}
