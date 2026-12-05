using GuitarDb.API.DTOs;
using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class TradeInSoldPriceTests
{
    private static ProductPrice Product(decimal? median = 1850m, int saleCount = 23, bool isBroad = false) => new()
    {
        ProductId = "12345",
        Title = "Gibson Les Paul Standard '50s",
        WebUrl = "https://reverb.com/p/gibson-les-paul-standard-50s",
        UsedLowPrice = 1500m,
        NewLowPrice = 2799m,
        Median = median,
        SaleCount = saleCount,
        WindowMonths = 6,
        IsBroad = isBroad,
    };

    private static SoldPriceResult Result(string source, ProductPrice? product = null, bool strong = false, bool stale = false) =>
        new() { Product = product ?? Product(), MatchSource = source, StrongTextMatch = strong, Stale = stale };

    [Fact]
    public void A_manual_match_with_enough_sales_is_trusted()
    {
        var dto = TradeInSoldPriceDto.From(Result(MatchSources.Manual), "2019", "title");

        Assert.True(dto.PriceReliable);
        Assert.Null(dto.UnreliableReason);
        Assert.Equal("12345", dto.ProductId);
        Assert.Equal("Gibson Les Paul Standard '50s", dto.ProductTitle);
        Assert.Equal("https://reverb.com/p/gibson-les-paul-standard-50s", dto.ProductUrl);
        Assert.Equal(1850m, dto.SoldMedian);
        Assert.Equal(23, dto.SoldSaleCount);
        Assert.Equal(6, dto.SoldWindowMonths);
        Assert.Equal(MatchSources.Manual, dto.MatchSource);
        Assert.Equal(1500m, dto.PriceGuideLow);
        Assert.Equal(2799m, dto.PriceGuideHigh);
        Assert.Equal("2019", dto.DetectedYear);
        Assert.Equal("title", dto.YearSource);
        Assert.False(dto.LookupError);
    }

    [Fact]
    public void A_loose_text_match_is_shown_but_not_trusted()
    {
        var dto = TradeInSoldPriceDto.From(Result(MatchSources.TextSearch), null, null);

        Assert.False(dto.PriceReliable);
        Assert.Equal(UnreliableReasons.TextMatch, dto.UnreliableReason);
        Assert.Equal(1850m, dto.SoldMedian);
    }

    [Fact]
    public void A_strong_text_match_is_trusted()
    {
        Assert.True(TradeInSoldPriceDto.From(Result(MatchSources.TextSearch, strong: true), null, null).PriceReliable);
    }

    [Fact]
    public void Few_sales_a_broad_product_and_stale_sales_are_not_trusted()
    {
        Assert.Equal(UnreliableReasons.FewSales,
            TradeInSoldPriceDto.From(Result(MatchSources.Alias, Product(saleCount: 3)), null, null).UnreliableReason);
        Assert.Equal(UnreliableReasons.FewSales,
            TradeInSoldPriceDto.From(Result(MatchSources.Manual, Product(median: null, saleCount: 0)), null, null).UnreliableReason);
        Assert.Equal(UnreliableReasons.BroadProduct,
            TradeInSoldPriceDto.From(Result(MatchSources.Alias, Product(isBroad: true)), null, null).UnreliableReason);
        Assert.Equal(UnreliableReasons.Stale,
            TradeInSoldPriceDto.From(Result(MatchSources.Alias, stale: true), null, null).UnreliableReason);
    }

    [Fact]
    public void A_broad_product_confirmed_by_hand_is_trusted()
    {
        Assert.True(TradeInSoldPriceDto.From(Result(MatchSources.Manual, Product(isBroad: true)), null, null).PriceReliable);
    }

    [Fact]
    public void No_match_carries_only_the_year_and_the_lookup_error()
    {
        var dto = TradeInSoldPriceDto.From(new SoldPriceResult { LookupError = true }, "1990s", "description");

        Assert.Null(dto.ProductId);
        Assert.Null(dto.SoldMedian);
        Assert.False(dto.PriceReliable);
        Assert.Null(dto.UnreliableReason);
        Assert.True(dto.LookupError);
        Assert.Equal("1990s", dto.DetectedYear);
    }

    /// <summary>The deal finders and the trade-in panel must agree on what's trusted.</summary>
    [Theory]
    [InlineData(MatchSources.TextSearch, false, 23, false, false)]
    [InlineData(MatchSources.TextSearch, true, 23, false, false)]
    [InlineData(MatchSources.ListingLink, false, 3, false, false)]
    [InlineData(MatchSources.Alias, false, 23, true, false)]
    [InlineData(MatchSources.Manual, false, 23, true, false)]
    [InlineData(MatchSources.Alias, false, 23, false, true)]
    public void Matches_the_deal_finder_rule(string source, bool strong, int saleCount, bool isBroad, bool stale)
    {
        var result = Result(source, Product(saleCount: saleCount, isBroad: isBroad), strong, stale);
        var buy = new PotentialBuy { Price = 1000m };

        SoldPriceService.Apply(buy, result, canShip: true, thresholdPercent: 110);
        var dto = TradeInSoldPriceDto.From(result, null, null);

        Assert.Equal(buy.PriceReliable, dto.PriceReliable);
        Assert.Equal(buy.UnreliableReason, dto.UnreliableReason);
    }
}
