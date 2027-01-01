using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;
using GuitarDb.API.Services;
using MongoDB.Bson;

namespace GuitarDb.API.Tests;

public class RemovalTaskTests
{
    /// <summary>When the shop began adding these tasks: 7 AM in Ohio.</summary>
    private static readonly DateTime Start = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Later = Start.AddDays(2);
    private const string Guitar = "Ibanez RGR762AHBFWK Prestige - Weathered Black";

    // ---- Reverb ----

    private static ReverbOrder Sale(string title = Guitar, string status = "paid", DateTime? paid = null, long cents = 129900) => new()
    {
        OrderNumber = "42", Title = title, Status = status, CreatedAt = paid ?? Later, PaidAt = paid ?? Later,
        AmountProduct = new() { AmountCents = cents, Currency = "USD" }
    };

    [Fact]
    public void A_reverb_sale_comes_off_the_other_three()
    {
        var task = Assert.Single(RemovalTaskRules.FromReverb([Sale()], Start)).ToTask();

        Assert.Equal($"Remove {Guitar} from Sweetwater Gear Exchange, eBay and Facebook", task.Title);
        Assert.Equal("delist:reverb:42", task.Key);
        Assert.Equal("2027-01-02", task.DueDate);
        Assert.Equal(OwnerTaskSource.Shop, task.Source);
        Assert.True(task.Urgent);
    }

    [Fact]
    public void It_is_due_the_shops_day_of_the_sale()
    {
        // Still January 2 in Ohio.
        var seed = Assert.Single(RemovalTaskRules.FromReverb([Sale(paid: new DateTime(2027, 1, 3, 3, 0, 0, DateTimeKind.Utc))], Start));
        Assert.Equal("2027-01-02", seed.DueDate);
    }

    [Theory]
    [InlineData("paid", 1)]
    [InlineData("shipped", 1)] // shipped before the first check
    [InlineData("picked_up", 1)]
    [InlineData("unpaid", 0)]
    [InlineData("payment_pending", 0)]
    [InlineData("cancelled", 0)]
    [InlineData("refunded", 0)]
    public void Only_a_reverb_sale_that_stands_counts(string status, int tasks) =>
        Assert.Equal(tasks, RemovalTaskRules.FromReverb([Sale(status: status)], Start).Count());

    [Fact]
    public void A_reverb_sale_from_before_the_start_is_left_alone() =>
        Assert.Empty(RemovalTaskRules.FromReverb([Sale("Ibanez AZ2203N-BK Prestige", paid: Start.AddMinutes(-1))], Start));

    [Theory]
    [InlineData("SKB 1SKB-66 Deluxe Universal Guitar Case", 120, true)]
    [InlineData("SKB 3i-4217-66 iSeries Waterproof Flight Case", 399, true)] // dear, but only ever a case
    [InlineData("Used Gator GC-ELECTRIC-A Case", 90, true)]
    [InlineData("Fender Deluxe Hardshell Case - Black Tolex", 140, true)]
    [InlineData("Gibson Hard Case for Les Paul", 450, true)]
    [InlineData("PRS Gig Bag", 60, true)]
    [InlineData("Ernie Ball Regular Slinky Strings", 8, true)]
    [InlineData("Fender Monogrammed Strap", 20, true)]
    [InlineData("Guitar Shipping Boxes", 40, true)]
    [InlineData("Gibson Les Paul Standard Hard Case", 1999, false)] // a guitar in its case
    [InlineData("Squier Affinity Stratocaster w/ Gig Bag", 180, false)]
    [InlineData("Ibanez RG550 2019 - Hard Case", 250, false)]
    [InlineData("Epiphone SG with Case for sale", 280, false)]
    [InlineData("Taylor 214ce, Case", 299, false)]
    [InlineData("Ibanez RGA742FM 7-String", 700, false)]
    [InlineData("Boss CE-2W Chorus Pedal", 180, false)]
    [InlineData("Fender Blues Junior IV Amp", 550, false)]
    public void Cases_and_supplies_get_no_task(string title, int dollars, bool skipped) =>
        Assert.Equal(skipped ? 0 : 1, RemovalTaskRules.FromReverb([Sale(title, cents: dollars * 100)], Start).Count());

    // ---- The website ----

    private static MyListing Listed(string title = Guitar, bool disabled = false, DateTime? at = null, string? seller = null) => new()
    {
        Id = ObjectId.GenerateNewId(at ?? Start.AddDays(-30)).ToString(), ListingTitle = title, Price = 1299m, Disabled = disabled, SellerId = seller
    };

    private static readonly MyListing Listing = Listed();

    private static Transaction Row(MyListing listing, string type = "sold", string? via = null, DateTime? date = null, DateTime? siteSaleAt = null) => new()
    {
        Id = "65f000000000000000000001", ListingId = listing.Id, GuitarName = listing.ListingTitle, TransactionType = type,
        SoldVia = via, Date = date ?? ShopCalendar.DayOf(Later), SiteSaleAt = siteSaleAt
    };

    private static Transaction SiteSale() => Row(Listing, via: "lukesguitarshop.com", siteSaleAt: Later);

    private static List<TaskSeed> FromWebsite(Transaction row, MyListing? listing = null) =>
        RemovalTaskRules.FromWebsite([row], [listing ?? Listing], Start).ToList();

    [Fact]
    public void A_website_sale_comes_off_all_four()
    {
        var seed = Assert.Single(FromWebsite(SiteSale()));
        Assert.Equal($"Remove {Guitar} from Reverb, Sweetwater Gear Exchange, eBay and Facebook", seed.Title);
        Assert.Equal("2027-01-02", seed.DueDate);
        Assert.True(seed.ToTask().Urgent);
    }

    [Theory]
    [InlineData("Gear Exchange")]
    [InlineData("eBay")]
    [InlineData("Facebook")]
    [InlineData("Cash")]
    [InlineData("Reverb")]
    [InlineData("lukesguitarshop.com")]
    [InlineData(null)]
    public void A_guitar_the_owner_marks_sold_by_hand_gets_none(string? via) =>
        Assert.Empty(FromWebsite(Row(Listing, via: via)));

    [Fact]
    public void Old_website_sales_and_guest_sellers_get_none()
    {
        var before = SiteSale();
        before.SiteSaleAt = Start.AddMinutes(-1);
        Assert.Empty(FromWebsite(before));

        var guests = Listed(seller: "65f000000000000000000009");
        Assert.Empty(FromWebsite(Row(guests, via: "lukesguitarshop.com", siteSaleAt: Later), guests));
    }

    [Fact]
    public void Editing_a_website_sale_is_not_a_new_sale_but_another_sale_is()
    {
        var row = SiteSale();
        var key = Assert.Single(FromWebsite(row)).Key;
        row.Date = row.Date.AddDays(1);
        row.Revenue = 900m;
        Assert.Equal(key, Assert.Single(FromWebsite(row)).Key);

        row.SiteSaleAt = Later.AddDays(9);
        Assert.NotEqual(key, Assert.Single(FromWebsite(row)).Key);
    }

    // ---- Emails ----

    private const string Link = "https://mail.google.com/mail/?authuser=shop@example.test#all/thread-f:18|msg-f:18";
    private static readonly BriefSale Email = new("Gear Exchange", "471117", Guitar, Later, 1275m, Link);

    private static ShopSale Emailed(string title = Guitar, string source = "Gear Exchange") =>
        EmailedSaleRules.Read(Email with { Title = title, Source = source }, Later.AddHours(1))!;

    private static ShopSale Matched(ShopSale sale, params MyListing[] listings)
    {
        var (result, listing) = EmailedSaleRules.Match(sale, listings, listings.Select(l => Row(l, "for_sale")).ToList());
        sale.Result = result;
        sale.ListingId = listing?.Id;
        return sale;
    }

    [Fact]
    public void An_emailed_sale_needs_everything_and_a_real_email()
    {
        var now = Later.AddHours(1);
        Assert.Equal("gear-exchange:471117", EmailedSaleRules.Read(Email, now)!.Key);
        Assert.Null(EmailedSaleRules.Read(Email with { Email = null }, now));
        Assert.Null(EmailedSaleRules.Read(Email with { Email = "https://evil.test/mail/" }, now));
        Assert.Null(EmailedSaleRules.Read(Email with { Reference = null }, now));
        Assert.Null(EmailedSaleRules.Read(Email with { Title = " " }, now));
        Assert.Null(EmailedSaleRules.Read(Email with { SoldAt = null }, now));
        Assert.Null(EmailedSaleRules.Read(Email with { SoldAt = now.AddHours(1) }, now));
        Assert.Null(EmailedSaleRules.Read(Email with { Source = "Reverb" }, now)); // comes from Reverb itself
    }

    [Theory]
    [InlineData("Gear Exchange", "Reverb, eBay and Facebook")]
    [InlineData("eBay", "Reverb, Sweetwater Gear Exchange and Facebook")]
    [InlineData("Facebook", "Reverb, Sweetwater Gear Exchange and eBay")]
    public void An_emailed_sale_of_one_clear_guitar_is_marked_and_comes_off_the_rest(string source, string places)
    {
        var sale = Matched(Emailed(source: source), Listing, Listed("Gibson SG Standard Dark 2021"));

        Assert.Equal((ShopSaleResult.Marked, Listing.Id), (sale.Result, sale.ListingId));
        Assert.Equal($"Remove {Guitar} from {places}", RemovalTaskRules.FromEmail(sale)!.Title);
    }

    [Fact]
    public void One_the_owner_already_disabled_gets_no_task()
    {
        // Disabled, and not written up yet.
        var sale = Matched(Emailed(), Listed(disabled: true));
        Assert.Equal(ShopSaleResult.ByHand, sale.Result);
        Assert.NotNull(sale.ListingId); // so its finance row can still be marked sold
        Assert.Null(RemovalTaskRules.FromEmail(sale));

        // Written up in Finances.
        var sold = Listed(disabled: true);
        Assert.Equal(ShopSaleResult.ByHand, EmailedSaleRules.Match(Emailed(), [sold], [Row(sold, via: "Gear Exchange")]).Result);
    }

    [Fact]
    public void An_unclear_sale_marks_nothing_and_asks_the_owner()
    {
        void Asks(string title, params MyListing[] listings)
        {
            var sale = Matched(Emailed(title), listings);
            Assert.Equal((ShopSaleResult.Unclear, null), (sale.Result, sale.ListingId));
            Assert.StartsWith($"Disable {title}: it sold on Sweetwater Gear Exchange", RemovalTaskRules.FromEmail(sale)!.Title);
        }

        Asks(Guitar);
        Asks(Guitar, Listed("Ibanez AZ2203N-BK Prestige - Black"));
        Asks(Guitar, Listed(), Listed()); // two alike
        Asks(Guitar, Listed(), Listed(disabled: true)); // the owner may have pulled the one that sold
        Asks(Guitar, Listed(at: Later.AddHours(1))); // listed after the sale
        Asks(Guitar, Listed(seller: "65f000000000000000000009"));
    }

    [Theory]
    [InlineData("Reverb")]
    [InlineData("lukesguitarshop.com")]
    public void A_guitar_that_already_sold_elsewhere_is_not_passed_over(string via)
    {
        var sold = Listed(disabled: true);
        Assert.Equal(ShopSaleResult.Unclear, EmailedSaleRules.Match(Emailed(), [sold], [Row(sold, via: via)]).Result);
    }

    [Fact]
    public void One_like_it_that_sold_long_ago_does_not_get_in_the_way()
    {
        var old = Listed(disabled: true);
        var live = Listed();
        var (result, listing) = EmailedSaleRules.Match(Emailed(), [old, live], [Row(old, via: "Cash", date: Later.AddDays(-90)), Row(live, "for_sale")]);
        Assert.Equal((ShopSaleResult.Marked, live.Id), (result, listing?.Id));
    }

    [Fact]
    public void The_very_same_title_settles_it_between_two_alike()
    {
        var other = Listed("Ibanez RGR762AHBFWK Prestige - Weathered Black with Upgraded Pickups");
        Assert.Equal(Listing.Id, Matched(Emailed(), other, Listing).ListingId);
    }

    [Fact]
    public void Ebays_shortened_name_finds_the_one_for_sale_beside_one_sold_before()
    {
        var sale = EmailedSaleRules.Read(new("eBay", "10-15633-08576", "Fender American Nashville B-Bender Telecaster with ...", Later, 1950m, Link), Later.AddHours(1))!;
        var live = Listed("Fender American Nashville B-Bender Telecaster with Maple Fretboard 2012 - 3-Color Sunburst");
        var before = Listed("Fender American Nashville B-Bender Telecaster with Maple Fretboard 2013 Black W/ OHSC", disabled: true);

        var (result, listing) = EmailedSaleRules.Match(sale, [live, before, Listed("Fender Telecaster Plus V2 1997 - Crimson Burst")],
            [Row(live, "for_sale"), Row(before, via: "Reverb", date: Later.AddDays(-20))]);

        Assert.Equal("ebay:10-15633-08576", sale.Key);
        Assert.Equal((ShopSaleResult.Marked, live.Id), (result, listing?.Id));
    }

    [Fact]
    public void An_email_fills_only_blanks_on_its_own_sale()
    {
        var sale = Emailed();
        var found = Email with { BuyerState = " ca", Carrier = "UPS", Tracking = "1Z 999 AA1 0123456784" };
        Transaction Sold(string via = "Gear Exchange") => Row(Listing, via: via, date: Later.Date);

        Assert.Equal(new EmailedSaleFill(1275m, "CA", "UPS", "1Z999AA10123456784"), EmailedSaleRules.Plan(Sold(), sale, found));
        Assert.Equal(new EmailedSaleFill(1275m, null, null, null), EmailedSaleRules.Plan(Sold(), sale, Email with { BuyerState = "California", Tracking = "soon" }));

        var filled = Sold();
        (filled.SalePrice, filled.BuyerState, filled.TrackingNumber) = (1200m, "OH", "9400");
        Assert.Null(EmailedSaleRules.Plan(filled, sale, found));

        Assert.Null(EmailedSaleRules.Plan(Sold("Reverb"), sale, found));
        Assert.Null(EmailedSaleRules.Plan(Row(Listing, "for_sale"), sale, found)); // back on sale
    }

    [Fact]
    public void An_emailed_case_gets_no_task() =>
        Assert.Null(RemovalTaskRules.FromEmail(Matched(Emailed("SKB 1SKB-66 Deluxe Guitar Case"), Listed("SKB 1SKB-66 Deluxe Guitar Case"))));

    // ---- Off Reverb ----

    [Fact]
    public void Only_a_sale_made_elsewhere_ends_the_reverb_listing()
    {
        Assert.Equal(Listing.Id, Assert.Single(FromWebsite(SiteSale())).ToTask().EndOnReverb);
        Assert.Equal(Listing.Id, RemovalTaskRules.FromEmail(Matched(Emailed(source: "eBay"), Listing))!.ToTask().EndOnReverb);
        Assert.Null(Assert.Single(RemovalTaskRules.FromReverb([Sale()], Start)).EndOnReverb);
        // Two alike: the owner has to say which one sold.
        Assert.Null(RemovalTaskRules.FromEmail(Matched(Emailed(), Listed(), Listed()))!.EndOnReverb);
    }

    [Fact]
    public void Once_off_reverb_the_task_names_only_the_others()
    {
        var ebay = RemovalTaskRules.FromEmail(Matched(Emailed(source: "eBay"), Listing))!.Title;
        Assert.Equal($"Remove {Guitar} from Sweetwater Gear Exchange and Facebook", RemovalTaskRules.WithoutReverb(ebay));
        Assert.Equal($"Remove {Guitar} from Sweetwater Gear Exchange, eBay and Facebook",
            RemovalTaskRules.WithoutReverb(Assert.Single(FromWebsite(SiteSale())).Title));
        Assert.Equal("take the ibanez down", RemovalTaskRules.WithoutReverb("take the ibanez down"));
    }

    // ---- On the board ----

    [Fact]
    public void Syncing_again_adds_nothing_and_brings_nothing_back()
    {
        var seeds = FromWebsite(SiteSale());
        foreach (var (status, dismissed) in new[] { (OwnerTaskStatus.Todo, false), (OwnerTaskStatus.Done, false), (OwnerTaskStatus.Todo, true) })
        {
            var saved = seeds[0].ToTask();
            saved.Status = status;
            saved.Dismissed = dismissed;
            var plan = OwnerTaskRules.Plan(seeds, [saved], new HashSet<string> { RemovalTaskRules.Kind });
            Assert.Empty(plan.Add);
            Assert.Empty(plan.Reopen);
            Assert.Empty(plan.Finish);
        }
    }

    [Fact]
    public void It_stays_open_until_the_owner_closes_it()
    {
        // The Reverb one is never among the board's own seeds.
        var saved = RemovalTaskRules.FromReverb([Sale()], Start).Single().ToTask();
        Assert.Empty(OwnerTaskRules.Plan([], [saved], new HashSet<string> { RemovalTaskRules.Kind }).Finish);
    }

    [Theory]
    [InlineData("brief:delist-x", new[] { "reverb-sale:42" }, false)] // shipping it does not cover removing it
    [InlineData("brief:delist-x", new[] { "reverb-sale:42", "delist:reverb:42" }, true)]
    [InlineData("brief:ship-x", new[] { "delist:reverb:42" }, false)]
    [InlineData("brief:ship-x", new[] { "reverb-sale:42", "delist:reverb:42" }, true)]
    public void Shipping_and_removing_are_two_jobs_on_one_order(string key, string[] shopKeys, bool covered) =>
        Assert.Equal(covered, OwnerTaskRules.IsCovered(key, "42", shopKeys));

    [Fact]
    public void The_task_added_by_hand_is_urgent_too_and_others_are_not()
    {
        Assert.True(new OwnerTask { Key = "brief:delist-az2203n-bk-dec30" }.Urgent);
        Assert.False(new OwnerTask { Key = "reverb-sale:42" }.Urgent);
        Assert.False(new OwnerTask().Urgent);
    }

    [Fact]
    public void A_long_name_still_fits_the_boards_limit() =>
        Assert.InRange(Assert.Single(RemovalTaskRules.FromReverb([Sale(new string('x', 250))], Start)).Title.Length, 100, 200);
}
