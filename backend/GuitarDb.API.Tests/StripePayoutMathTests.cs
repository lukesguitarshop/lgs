using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class StripePayoutMathTests
{
    [Fact]
    public void A_single_guitar_gets_the_whole_payout()
    {
        Assert.Equal(new[] { 1941.70m }, StripePayoutMath.Allocate(1941.70m, new[] { 2000m }));
    }

    [Fact]
    public void Splits_by_price_and_the_shares_add_up_to_the_payout()
    {
        var shares = StripePayoutMath.Allocate(2912.70m, new[] { 2000m, 1000m });

        Assert.Equal(new[] { 1941.80m, 970.90m }, shares);
        Assert.Equal(2912.70m, shares.Sum());
    }

    [Fact]
    public void The_last_guitar_takes_the_rounding_remainder()
    {
        var shares = StripePayoutMath.Allocate(100m, new[] { 1m, 1m, 1m });

        Assert.Equal(new[] { 33.33m, 33.33m, 33.34m }, shares);
    }

    [Fact]
    public void Splits_evenly_when_the_prices_are_all_zero()
    {
        Assert.Equal(new[] { 5m, 5m }, StripePayoutMath.Allocate(10m, new[] { 0m, 0m }));
    }

    [Fact]
    public void No_items_means_no_shares()
    {
        Assert.Empty(StripePayoutMath.Allocate(10m, Array.Empty<decimal>()));
    }

    [Fact]
    public void Profit_is_revenue_less_purchase_and_shipping_with_blanks_as_zero()
    {
        Assert.Equal(358.13m, MongoDbService.ProfitOf(1358.13m, 1000m, null));
        Assert.Equal(298.13m, MongoDbService.ProfitOf(1358.13m, 1000m, 60m));
        Assert.Equal(1358.13m, MongoDbService.ProfitOf(1358.13m, null, null));
    }
}
