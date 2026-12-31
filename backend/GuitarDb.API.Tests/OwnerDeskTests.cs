using GuitarDb.API.Controllers;
using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;
using GuitarDb.API.Services;
using MongoDB.Bson;

namespace GuitarDb.API.Tests;

public class OwnerDeskTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 15, 0, 0, DateTimeKind.Utc);

    private static ReverbOrder Bought(string status, string number = "271001", string title = "Fender Lincoln Brewster Stratocaster 2019 - Present - Aztec Gold") => new()
    {
        OrderNumber = number,
        Title = title,
        Status = status,
        CreatedAt = Now.AddDays(-10),
        Total = new() { AmountCents = 145050, Currency = "USD" }
    };

    private static MyListing Listed(string title, DateTime at, string? sellerId = null) => new()
    {
        Id = ObjectId.GenerateNewId(at).ToString(), ListingTitle = title, Price = 1999m, SellerId = sellerId,
        ScrapedAt = Now
    };

    /// <summary>The row the scraper opens for a new listing: its asking price stands in for the cost.</summary>
    private static Transaction Placeholder(MyListing listing) => new()
    {
        ListingId = listing.Id, TransactionType = "for_sale", PurchasePrice = listing.Price,
        CreatedAt = Now.AddDays(-1), UpdatedAt = Now.AddDays(-1)
    };

    private static List<string> Keys(params ShopPurchase[] purchases) =>
        OwnerTaskRules.FromPurchases(purchases).Select(t => t.Key).ToList();

    // ---- Purchases ----

    [Fact]
    public void A_bought_guitar_has_one_card_whether_or_not_it_has_arrived()
    {
        Assert.Equal(["reverb:271001:list"], Keys(PurchaseRules.FromReverb(Bought("shipped"))!));
        Assert.Equal(["reverb:271001:list"], Keys(PurchaseRules.FromReverb(Bought("received"))!));
    }

    [Fact]
    public void An_unpaid_order_or_a_part_is_not_a_guitar_bought()
    {
        Assert.Null(PurchaseRules.FromReverb(Bought("unpaid")));
        Assert.Null(PurchaseRules.FromReverb(Bought("paid", title: "Fender Stratocaster neck only")));
        Assert.True(PurchaseRules.FromReverb(Bought("refunded"))!.Cancelled);
    }

    [Fact]
    public void The_same_order_from_the_api_and_an_email_is_one_purchase()
    {
        var email = PurchaseRules.FromEmail(new BriefPurchase("reverb", "#271001", "Fender Strat"), Now)!;

        Assert.Equal(PurchaseRules.FromReverb(Bought("paid"))!.Key, email.Key);
    }

    [Fact]
    public void An_email_purchase_needs_an_order_number()
    {
        Assert.Null(PurchaseRules.FromEmail(new BriefPurchase("Gear Exchange", "", "Fender Strat"), Now));
        Assert.Null(PurchaseRules.FromEmail(new BriefPurchase("Gear Exchange", "a:b", "Fender Strat"), Now));
        Assert.Equal("gear-exchange:475100", PurchaseRules.FromEmail(new BriefPurchase("Gear Exchange", "475100", "Fender Strat"), Now)!.Key);
    }

    [Fact]
    public void A_listing_is_matched_to_the_purchase_it_came_from()
    {
        var purchase = PurchaseRules.FromReverb(Bought("received"))!;
        var mine = Listed("Fender Lincoln Brewster Signature Stratocaster 2021 - Aztec Gold w/ OHSC", Now.AddDays(-1));
        var others = new[]
        {
            Listed("Gibson Les Paul Studio 2021 - Aztec Gold", Now.AddDays(-1)),
            Listed("Fender Lincoln Brewster Stratocaster - Aztec Gold", Now.AddDays(-40)), // here before it was bought
            Listed("Fender Lincoln Brewster Stratocaster - Aztec Gold", Now.AddDays(-1), sellerId: "guest")
        };

        Assert.Equal(mine.Id, Assert.Single(PurchaseRules.Match([purchase], [mine, .. others])).Listing.Id);
    }

    [Fact]
    public void Two_alike_guitars_are_not_guessed_at_but_only_one_is_still_to_list()
    {
        var one = PurchaseRules.FromReverb(Bought("received", "271001"))!;
        var two = PurchaseRules.FromReverb(Bought("received", "271002"))!;
        var listing = Listed("Fender Lincoln Brewster Stratocaster - Aztec Gold", Now.AddDays(-1));

        Assert.Empty(PurchaseRules.Match([one, two], [listing]));
        Assert.Single(PurchaseRules.NotYetListed([one, two], [listing], []));
    }

    [Fact]
    public void Different_years_are_different_guitars()
    {
        Assert.False(PurchaseRules.IsSameGuitar("Gibson SG Standard 2004 Cherry", "Gibson SG Standard 2021 Cherry"));
        Assert.True(PurchaseRules.IsSameGuitar("Gibson SG Standard 2012 - 2018 Cherry", "Gibson SG Standard 2015 Cherry"));
    }

    [Fact]
    public void A_guitar_the_books_say_is_sold_needs_no_listing()
    {
        var purchase = PurchaseRules.FromReverb(Bought("received"))!;

        Assert.Empty(PurchaseRules.NotYetListed([purchase], [],
            [new Transaction { TransactionType = "sold", PurchaseReference = "271001, 4417" }]));
        Assert.Single(PurchaseRules.NotYetListed([purchase], [],
            [new Transaction { TransactionType = "sold", PurchaseReference = "9271001" }]));
    }

    // ---- Finances ----

    [Fact]
    public void A_new_row_gets_the_purchase_and_its_real_cost()
    {
        var listing = Listed("Fender Lincoln Brewster Stratocaster", Now);

        var fill = PurchaseRules.Plan(PurchaseRules.FromReverb(Bought("received"))!, Placeholder(listing), listing);

        Assert.Equal(new PurchaseFill(new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc), "Reverb", "271001", 1450.50m), fill);
    }

    private static TradeInRequest Traded(string? type, string model = "RGR762") => new()
    {
        Id = "66f000000000000000000001", Brand = "Ibanez", Model = model, Status = TradeInStatus.Completed,
        Offers =
        [
            new() { CashOffer = 300m, StoreCreditOffer = 350m, DeclinedAt = Now.AddDays(-9) },
            new() { CashOffer = 500m, StoreCreditOffer = 600m, AcceptedType = type, AcceptedAt = type == null ? null : Now.AddDays(-8) }
        ],
        Shipping = new() { ReceivedAt = Now.AddDays(-3) },
        Payout = new() { CompletedAt = Now.AddDays(-2) }
    };

    [Theory]
    [InlineData(TradeInOfferType.Cash, 500)]
    [InlineData(TradeInOfferType.Credit, 600)]
    public void A_trade_in_fills_its_row_with_the_value_and_day_accepted(string type, int cost)
    {
        var listing = Listed("Ibanez RGR762 Prestige 2023 - Black", Now);
        var trade = Assert.Single(OwnerTaskRules.TradedIn([Traded(type)], Now.AddDays(-60)));

        Assert.Equal(listing.Id, Assert.Single(PurchaseRules.Match([trade], [listing])).Listing.Id);
        Assert.Equal(new PurchaseFill(new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc), "Trade", trade.Reference, cost),
            PurchaseRules.Plan(trade, Placeholder(listing), listing));
    }

    [Fact]
    public void A_trade_in_without_an_accepted_offer_gives_no_cost() =>
        Assert.Null(Assert.Single(OwnerTaskRules.TradedIn([Traded(null)], Now.AddDays(-60))).Total);

    [Fact]
    public void Different_model_numbers_are_different_guitars()
    {
        Assert.False(PurchaseRules.IsSameGuitar("Ibanez AZ2203N-BK Prestige 2023 - Present - Black", "Ibanez RGR762 Prestige 2023 - Black"));
        Assert.True(PurchaseRules.IsSameGuitar("Ibanez AZ2203N-BK Prestige 2023 - Present - Black", "Ibanez AZ2203NBK Prestige 2023 - Black"));
        Assert.True(PurchaseRules.IsSameGuitar("Gibson Les Paul Standard 1960s Neck Cherry", "Gibson Les Paul Standard Cherry 2022"));
    }

    [Fact]
    public void A_short_name_needs_a_model_number_to_match()
    {
        Assert.True(PurchaseRules.IsSameGuitar("Ibanez RGR762", "Ibanez RGR762 Prestige 2023 - Black"));
        Assert.False(PurchaseRules.IsSameGuitar("Ibanez RGR762", "Ibanez RG550 Genesis 2023 - Black"));
        Assert.False(PurchaseRules.IsSameGuitar("Gibson SG", "Gibson SG Standard 2021 - Cherry"));
        Assert.False(PurchaseRules.IsSameGuitar("Gibson ES335", "Epiphone ES335 Dot 2021 - Cherry"));
    }

    [Fact]
    public void Figures_the_owner_entered_are_never_replaced()
    {
        var listing = Listed("Fender Lincoln Brewster Stratocaster", Now);
        var purchase = PurchaseRules.FromReverb(Bought("received"))!;

        var typed = Placeholder(listing);
        typed.PurchasePrice = 1490m;
        Assert.Null(PurchaseRules.Plan(purchase, typed, listing).Cost);

        // Saved by hand at the same figure as the asking price.
        var confirmed = Placeholder(listing);
        confirmed.UpdatedAt = confirmed.CreatedAt.AddHours(1);
        Assert.Null(PurchaseRules.Plan(purchase, confirmed, listing).Cost);

        var sold = Placeholder(listing);
        sold.TransactionType = "sold";
        Assert.Null(PurchaseRules.Plan(purchase, sold, listing).Cost);

        var elsewhere = Placeholder(listing);
        elsewhere.PurchaseReference = "475100";
        Assert.True(PurchaseRules.Plan(purchase, elsewhere, listing).IsEmpty);
    }

    // ---- The board ----

    private static OwnerTask Saved(string key, string status = OwnerTaskStatus.Todo, bool auto = false, bool dismissed = false) =>
        new() { Key = key, Title = key, Status = status, AutoFinished = auto, Dismissed = dismissed, Source = OwnerTaskSource.Shop };

    [Fact]
    public void The_board_follows_the_shop()
    {
        var plan = OwnerTaskRules.Plan(
            [new("order:1", "Ship", "/"), new("order:2", "Ship", "/"), new("order:3", "Ship", "/"), new("order:4", "Ship", "/")],
            [
                Saved("order:2", OwnerTaskStatus.Done, auto: true), // ticked off by the shop, needed again
                Saved("order:3", OwnerTaskStatus.Done),             // ticked off by the owner
                Saved("order:4", dismissed: true),                  // deleted by the owner
                Saved("order:5")                                    // shipped since
            ]);

        Assert.Equal(["order:1"], plan.Add.Select(t => t.Key));
        Assert.Equal(["order:2"], plan.Reopen.Select(t => t.Key!));
        Assert.Equal(["order:5"], plan.Finish.Select(t => t.Key!));
    }

    [Fact]
    public void Reverb_being_down_does_not_tick_off_its_parcels()
    {
        var plan = OwnerTaskRules.Plan([], [Saved("reverb-sale:9"), Saved("order:5")], new HashSet<string> { "reverb-sale" });

        Assert.Equal(["order:5"], plan.Finish.Select(t => t.Key!));
    }

    [Theory]
    [InlineData("271001", true)]
    [InlineData("#271001", true)]
    [InlineData("27100", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void An_emailed_order_the_shop_already_follows_is_not_added_again(string? reference, bool covered) =>
        Assert.Equal(covered, OwnerTaskRules.IsCovered("brief:x", reference, ["reverb:271001:list", "order:1"]));

    [Fact]
    public void An_order_needs_shipping_until_it_has_tracking()
    {
        var order = new Order { Status = "completed", OrderType = OrderType.Sale, CreatedAt = Now.AddDays(-1) };
        Assert.True(OwnerTaskRules.NeedsShipping(order, Now));

        order.TrackingNumber = "1Z";
        Assert.False(OwnerTaskRules.NeedsShipping(order, Now));
    }

    [Theory]
    [InlineData("2026-12-28T15:00:00Z", "2026-12-31")] // Monday
    [InlineData("2026-12-25T15:00:00Z", "2026-12-30")] // Friday: the weekend does not count
    [InlineData("2026-12-29T03:00:00Z", "2026-12-31")] // still Monday evening in Ohio
    public void Shipping_is_due_in_three_business_days(string paid, string due) =>
        Assert.Equal(due, OwnerTaskRules.ShipBy(DateTime.Parse(paid).ToUniversalTime()));

    // ---- The brief ----

    [Theory]
    [InlineData("ein", "brief:ein")]
    [InlineData("brief:ein", "brief:ein")]
    [InlineData("order:65f", "brief:order-65f")] // cannot reach a shop task
    [InlineData("!!", null)]
    [InlineData(null, null)]
    public void Every_key_claude_sends_stays_under_brief(string? given, string? key) =>
        Assert.Equal(key, OwnerDeskService.KeyFor(given));

    [Fact]
    public void A_brief_line_is_text_with_or_without_its_email()
    {
        var items = System.Text.Json.JsonSerializer.Deserialize<List<BriefItem>>(
            """["Plain", {"text":"Linked","email":"https://mail.google.com/mail/#all/1"}, {"text":"None","email":null}]""")!;
        Assert.Equal(new[] { "Plain", "Linked", "None" }, items.Select(i => i.Text));
        Assert.Equal(new[] { null, "https://mail.google.com/mail/#all/1", null }, items.Select(i => i.Email));
    }

    [Theory]
    [InlineData("https://mail.google.com/mail/?authuser=shop@example.test#all/thread-f:18|msg-f:18", true)]
    [InlineData("http://mail.google.com/mail/#all/1", false)]
    [InlineData("https://mail.google.com.evil.test/mail/", false)]
    [InlineData("https://mail.google.com@evil.test/mail/", false)]
    [InlineData("https://evil.test/mail/", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_gmail_links_reach_the_board(string? link, bool kept) =>
        Assert.Equal(kept, OwnerDeskService.GmailLink(link) != null);

    [Fact]
    public void A_link_to_one_message_in_a_thread_is_kept_as_gmail_wrote_it()
    {
        const string link = "https://mail.google.com/mail/?authuser=shop@example.test#all/thread-f:18|msg-f:19";
        Assert.Equal(link, OwnerDeskService.GmailLink(link));
    }

    [Fact]
    public void A_guitar_counts_as_listed_from_when_the_shop_had_it()
    {
        var added = MongoDB.Bson.ObjectId.GenerateNewId(Now).ToString();
        Assert.Equal(Now, OwnerDeskService.FirstListed(new MyListing { Id = added, ListedAt = Now.AddDays(-4) }), TimeSpan.FromSeconds(1));
        Assert.Equal(Now, OwnerDeskService.FirstListed(new MyListing { Id = added }), TimeSpan.FromSeconds(1));
        Assert.Equal(Now.AddDays(1), OwnerDeskService.FirstListed(new MyListing { Id = added, ListedAt = Now.AddDays(1) }));
    }

    [Fact]
    public void A_rerun_is_going_until_its_brief_arrives_or_it_takes_too_long()
    {
        Assert.False(BriefRunner.IsRunning(null, null, Now));
        Assert.True(BriefRunner.IsRunning(Now.AddMinutes(-3), Now.AddHours(-5), Now));
        Assert.True(BriefRunner.IsRunning(Now.AddMinutes(-3), null, Now));
        Assert.False(BriefRunner.IsRunning(Now.AddMinutes(-3), Now.AddMinutes(-1), Now));
        Assert.False(BriefRunner.IsRunning(Now.AddMinutes(-11), Now.AddHours(-5), Now));
    }

    [Fact]
    public void The_brief_is_closed_without_the_right_key()
    {
        var key = new string('k', 40);
        Assert.True(BriefController.IsKey(key, key));
        Assert.False(BriefController.IsKey("", key));
        Assert.False(BriefController.IsKey("wrong", key));
        Assert.False(BriefController.IsKey("", ""));
        Assert.False(BriefController.IsKey("", null));
        Assert.False(BriefController.IsKey("short", "short"));
    }
}
