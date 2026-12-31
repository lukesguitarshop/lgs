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

    // ---- The books ----

    private static readonly MyListing Listing = new() { Id = ObjectId.GenerateNewId().ToString(), ListingTitle = Guitar, Price = 1299m };

    private static Transaction Sold(string? via, DateTime? date = null) => new()
    {
        Id = "65f000000000000000000001", ListingId = Listing.Id, GuitarName = Guitar, TransactionType = "sold",
        SoldVia = via, Date = date ?? ShopCalendar.DayOf(Later), SoldRecordedAt = Later
    };

    private static List<TaskSeed> FromBooks(Transaction row, params OwnerTask[] brief) =>
        RemovalTaskRules.FromBooks([row], [Listing], brief, Start).ToList();

    [Theory]
    [InlineData("lukesguitarshop.com", "Reverb, Sweetwater Gear Exchange, eBay and Facebook")]
    [InlineData("Gear Exchange", "Reverb, the website, eBay and Facebook")]
    [InlineData("eBay", "Reverb, the website, Sweetwater Gear Exchange and Facebook")]
    [InlineData("Facebook", "Reverb, the website, Sweetwater Gear Exchange and eBay")]
    [InlineData("Cash", "Reverb, the website, Sweetwater Gear Exchange, eBay and Facebook")] // where it sold is not known
    [InlineData(null, "Reverb, the website, Sweetwater Gear Exchange, eBay and Facebook")]
    public void Any_other_sale_comes_off_everywhere_it_did_not_sell(string? via, string places)
    {
        var seed = Assert.Single(FromBooks(Sold(via)));
        Assert.Equal($"Remove {Guitar} from {places}", seed.Title);
        Assert.Equal("2027-01-02", seed.DueDate);
        Assert.True(seed.ToTask().Urgent);
    }

    [Theory]
    [InlineData("Reverb")] // its order makes the task
    [InlineData("Insurance")]
    [InlineData("Restocking Fee")]
    public void Rows_that_are_not_a_sale_to_act_on_get_none(string via) => Assert.Empty(FromBooks(Sold(via)));

    [Fact]
    public void Old_sales_get_none()
    {
        var before = Sold("eBay");
        before.SoldRecordedAt = null; // sold before the stamp existed, whatever is edited now
        Assert.Empty(FromBooks(before));

        // An old sale typed in today.
        Assert.Empty(FromBooks(Sold("eBay", date: new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc))));
    }

    [Fact]
    public void Only_the_shops_own_listed_guitars_count()
    {
        Assert.Empty(RemovalTaskRules.FromBooks([Sold("eBay")], [], [], Start));
        var guests = new MyListing { Id = Listing.Id, ListingTitle = Guitar, Price = 1299m, SellerId = "65f000000000000000000009" };
        Assert.Empty(RemovalTaskRules.FromBooks([Sold("lukesguitarshop.com")], [guests], [], Start));
    }

    [Fact]
    public void A_row_typed_in_by_hand_is_matched_to_its_listing_by_name()
    {
        var row = Sold("eBay");
        row.ListingId = null;
        Assert.Single(FromBooks(row));
        row.GuitarName = "Something never listed";
        Assert.Empty(FromBooks(row));
    }

    [Fact]
    public void Becoming_sold_is_stamped_once_and_editing_the_row_is_not_a_new_sale()
    {
        var row = Sold("eBay");
        row.SoldRecordedAt = null;
        row.TransactionType = "for_sale";
        row.ChangeType("sold", Later);
        var key = Assert.Single(FromBooks(row)).Key;

        row.ChangeType("sold", Later.AddDays(3));
        row.Date = row.Date.AddDays(1);
        row.SoldVia = "Gear Exchange";
        Assert.Equal(key, Assert.Single(FromBooks(row)).Key);

        // Sent back, listed again and sold again.
        row.ChangeType("for_sale", Later.AddDays(5));
        Assert.Empty(FromBooks(row));
        row.ChangeType("sold", Later.AddDays(9));
        Assert.NotEqual(key, Assert.Single(FromBooks(row)).Key);
    }

    [Fact]
    public void A_sale_the_brief_already_made_the_task_for_gets_no_second_one()
    {
        OwnerTask Brief(string title, DateTime created, string key = "brief:delist-x") =>
            new() { Key = key, Title = title, CreatedAt = created, Status = OwnerTaskStatus.Done, Source = OwnerTaskSource.Brief };
        const string title = "Remove Ibanez RGR762AHBFWK from Reverb, eBay and Facebook";

        Assert.Empty(FromBooks(Sold("Gear Exchange"), Brief(title, Later)));
        // Typed in, and dated, three days after the email.
        Assert.Empty(FromBooks(Sold("Gear Exchange"), Brief(title, Later.AddDays(-3))));

        Assert.Single(FromBooks(Sold("Gear Exchange"), Brief("Remove Ibanez AZ2203N-BK from eBay and Facebook", Later)));
        Assert.Single(FromBooks(Sold("Gear Exchange"), Brief("Ship Ibanez RGR762AHBFWK", Later, "brief:ship-gx-1")));
        Assert.Single(FromBooks(Sold("Gear Exchange"), Brief(title, Later.AddDays(-60)))); // an earlier one like it
        Assert.Single(FromBooks(Sold("lukesguitarshop.com"), Brief(title, Later)));
    }

    // ---- On the board ----

    [Fact]
    public void Syncing_again_adds_nothing_and_brings_nothing_back()
    {
        var seeds = FromBooks(Sold("eBay"));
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
