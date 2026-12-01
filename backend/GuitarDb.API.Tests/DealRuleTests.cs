using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class DealRuleTests
{
    private static ProductPrice Product(decimal? median = 2000, int sales = 12, bool broad = false) => new()
    {
        ProductId = "104712",
        Title = "Gibson Les Paul Standard '50s P-90",
        WebUrl = "https://reverb.com/p/x",
        Median = median,
        SaleCount = sales,
        WindowMonths = 6,
        IsBroad = broad,
        UsedLowPrice = 1700,
        NewLowPrice = 2600,
    };

    private static PotentialBuy Buy(decimal delivered) => new() { Price = delivered, TotalPrice = delivered };

    private static SoldPriceResult Match(ProductPrice? product, string source = MatchSources.ListingLink, bool strong = false, bool stale = false) =>
        new() { Product = product, MatchSource = source, StrongTextMatch = strong, Stale = stale };

    [Fact]
    public void At_or_under_80_percent_of_median_is_a_deal()
    {
        var buy = Buy(1600);
        SoldPriceService.Apply(buy, Match(Product()), canShip: true, thresholdPercent: 80);

        Assert.True(buy.IsDeal);
        Assert.True(buy.HasPriceGuide);
        Assert.Equal(20m, buy.DiscountPercent);
        Assert.Equal(2000m, buy.SoldMedian);
        Assert.Equal(1700m, buy.PriceGuideLow);
        Assert.Equal("104712", buy.ProductId);
    }

    [Fact]
    public void Over_80_percent_is_priced_but_not_a_deal()
    {
        var buy = Buy(1601);
        SoldPriceService.Apply(buy, Match(Product()), canShip: true, thresholdPercent: 80);

        Assert.False(buy.IsDeal);
        Assert.True(buy.PriceReliable);
    }

    [Fact]
    public void Not_shipping_to_us_is_never_a_deal()
    {
        var buy = Buy(1000);
        SoldPriceService.Apply(buy, Match(Product()), canShip: false, thresholdPercent: 80);

        Assert.False(buy.IsDeal);
    }

    [Theory]
    [InlineData(MatchSources.TextSearch, false, 12, false, false, UnreliableReasons.TextMatch)]
    [InlineData(MatchSources.ListingLink, false, 4, false, false, UnreliableReasons.FewSales)]
    [InlineData(MatchSources.Alias, false, 12, true, false, UnreliableReasons.BroadProduct)]
    [InlineData(MatchSources.Manual, false, 12, false, true, UnreliableReasons.Stale)]
    [InlineData(MatchSources.Manual, false, 3, false, false, UnreliableReasons.FewSales)]
    public void Untrusted_prices_show_but_are_never_deals(string source, bool strong, int sales, bool broad, bool stale, string reason)
    {
        var buy = Buy(1000);
        SoldPriceService.Apply(buy, Match(Product(sales: sales, broad: broad), source, strong, stale), canShip: true, thresholdPercent: 80);

        Assert.False(buy.IsDeal);
        Assert.False(buy.HasPriceGuide);
        Assert.Equal(reason, buy.UnreliableReason);
        Assert.Equal(2000m, buy.SoldMedian);
    }

    [Fact]
    public void Broad_product_confirmed_by_hand_is_trusted()
    {
        var buy = Buy(1000);
        SoldPriceService.Apply(buy, Match(Product(broad: true), MatchSources.Manual), canShip: true, thresholdPercent: 80);

        Assert.True(buy.PriceReliable);
        Assert.True(buy.IsDeal);
    }

    [Fact]
    public void Strong_text_match_is_trusted()
    {
        var buy = Buy(1000);
        SoldPriceService.Apply(buy, Match(Product(), MatchSources.TextSearch, strong: true), canShip: true, thresholdPercent: 80);

        Assert.True(buy.IsDeal);
        Assert.Null(buy.UnreliableReason);
    }

    [Fact]
    public void Median_over_budget_is_not_a_deal()
    {
        var buy = Buy(2000);
        SoldPriceService.Apply(buy, Match(Product(median: 4000)), canShip: true, thresholdPercent: 80);

        Assert.False(buy.IsDeal);
    }

    [Fact]
    public void No_product_clears_earlier_pricing()
    {
        var buy = Buy(1000);
        SoldPriceService.Apply(buy, Match(Product()), canShip: true, thresholdPercent: 80);
        SoldPriceService.Apply(buy, new SoldPriceResult(), canShip: true, thresholdPercent: 80);

        Assert.Null(buy.ProductId);
        Assert.Null(buy.SoldMedian);
        Assert.False(buy.IsDeal);
        Assert.False(buy.HasPriceGuide);
    }

    [Fact]
    public void Product_with_no_sales_is_few_sales()
    {
        var buy = Buy(1000);
        SoldPriceService.Apply(buy, Match(Product(median: null, sales: 0)), canShip: true, thresholdPercent: 80);

        Assert.Equal(UnreliableReasons.FewSales, buy.UnreliableReason);
        Assert.Null(buy.DiscountPercent);
    }

    [Theory]
    [InlineData(1700, true)]     // exactly 15% under the $2,000 median
    [InlineData(1699.99, true)]
    [InlineData(1700.01, false)] // just short of 15% under
    [InlineData(2000, false)]
    public void No_offer_listing_is_kept_only_at_15_percent_or_more_under_the_median(decimal delivered, bool kept)
    {
        var buy = Buy(delivered);
        SoldPriceService.Apply(buy, Match(Product()), canShip: true, thresholdPercent: 110);

        Assert.Equal(kept, SoldPriceService.KeepsListing(buy, offersEnabled: false));
    }

    [Fact]
    public void No_offer_listing_is_judged_on_the_delivered_price()
    {
        // $1,650 asking is under the line, but $100 shipping puts it over
        var buy = new PotentialBuy { Price = 1650, TotalPrice = 1750 };
        SoldPriceService.Apply(buy, Match(Product()), canShip: true, thresholdPercent: 110);

        Assert.False(SoldPriceService.KeepsListing(buy, offersEnabled: false));
    }

    [Theory]
    [InlineData(1700.01)]
    [InlineData(2500)]
    public void Listing_that_takes_offers_is_kept_at_any_price(decimal delivered)
    {
        var buy = Buy(delivered);
        SoldPriceService.Apply(buy, Match(Product()), canShip: true, thresholdPercent: 110);

        Assert.True(SoldPriceService.KeepsListing(buy, offersEnabled: true));
    }

    [Fact]
    public void Listing_that_takes_offers_is_kept_without_a_price()
    {
        var buy = Buy(1000);
        SoldPriceService.Apply(buy, new SoldPriceResult(), canShip: true, thresholdPercent: 110);

        Assert.True(SoldPriceService.KeepsListing(buy, offersEnabled: true));
    }

    [Fact]
    public void No_offer_listing_without_a_trusted_median_is_dropped()
    {
        var unpriced = Buy(1000);
        SoldPriceService.Apply(unpriced, new SoldPriceResult(), canShip: true, thresholdPercent: 110);
        Assert.False(SoldPriceService.KeepsListing(unpriced, offersEnabled: false));

        // Half the median, but the median comes from a loose text match
        var untrusted = Buy(1000);
        SoldPriceService.Apply(untrusted, Match(Product(), MatchSources.TextSearch), canShip: true, thresholdPercent: 110);
        Assert.False(SoldPriceService.KeepsListing(untrusted, offersEnabled: false));
    }

    [Fact]
    public void No_offer_threshold_can_be_set()
    {
        var buy = Buy(1800);
        SoldPriceService.Apply(buy, Match(Product()), canShip: true, thresholdPercent: 110);

        Assert.False(SoldPriceService.KeepsListing(buy, offersEnabled: false, noOfferThresholdPercent: 85));
        Assert.True(SoldPriceService.KeepsListing(buy, offersEnabled: false, noOfferThresholdPercent: 90));
    }

    [Theory]
    [InlineData("Player II Stratocaster", "Fender Player II Stratocaster", true)]
    [InlineData("Player II Stratocaster - Black", "Fender Player II Stratocaster", true)]
    [InlineData("Player II Stratocaster HSS w/ upgraded pickups and locking tuners", "Fender Player II Stratocaster", false)]
    [InlineData("Player II Stratocaster", "Fender Player II Stratocaster Left-Handed", false)]
    [InlineData("American Standard", "Fender American Standard Stratocaster 1986 - 2000", false)]
    public void Strong_match_needs_the_names_to_agree(string model, string productTitle, bool strong)
    {
        Assert.Equal(strong, ProductMatcher.IsStrongMatch(model, null, new ProductCandidate("1", productTitle, "Fender"), "Fender"));
    }

    [Fact]
    public void Stored_price_is_re_judged_at_a_new_threshold()
    {
        // Les Paul Studio Deluxe II: $824 delivered against a $950 median - 13% below
        var buy = new PotentialBuy { Price = 770, TotalPrice = 824, SoldMedian = 950, PriceReliable = true };

        Assert.False(SoldPriceService.QualifiesAsDeal(buy, canShip: true, thresholdPercent: 80));
        Assert.True(SoldPriceService.QualifiesAsDeal(buy, canShip: true, thresholdPercent: 110));
        Assert.False(SoldPriceService.QualifiesAsDeal(buy, canShip: false, thresholdPercent: 110));

        buy.PriceReliable = false;
        Assert.False(SoldPriceService.QualifiesAsDeal(buy, canShip: true, thresholdPercent: 110));
    }
}
