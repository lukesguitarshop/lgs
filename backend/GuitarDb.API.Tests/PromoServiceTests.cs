using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class PromoServiceTests
{
    private const string UserId = "64b000000000000000000001";
    private static readonly DateTime DuringPromo = new(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(300, 60)]    // under the cap: a plain 20%
    [InlineData(500, 100)]   // exactly at it
    [InlineData(2400, 100)]  // over it
    public void The_discount_is_20_percent_up_to_100_dollars(int price, int expected)
    {
        var promo = PromoService.Christmas();

        Assert.Equal(expected, DiscountRules.ComputeDiscount([price], promo.PercentOff, promo.MaxAmountOff));
    }

    [Fact]
    public void The_cap_is_per_order_not_per_guitar()
    {
        Assert.Equal(100m, DiscountRules.ComputeDiscount([400m, 900m], 20m, 100m));
    }

    [Fact]
    public void Someone_who_has_bought_a_guitar_cannot_use_it()
    {
        var check = DiscountRules.Evaluate(
            PromoService.Christmas(), DuringPromo, UserId, usesByUser: 0, isNewCustomer: false);

        Assert.False(check.Valid);
        Assert.Equal(DiscountRules.NewCustomersOnly, check.Error);
    }

    [Fact]
    public void Past_customers_can_still_use_ordinary_codes()
    {
        var code = new DiscountCode
        {
            Code = "STRUM-1220", PercentOff = 5m, StartsAt = DuringPromo.AddDays(-1), ExpiresAt = DuringPromo.AddDays(1)
        };

        Assert.True(DiscountRules.Evaluate(code, DuringPromo, UserId, 0, isNewCustomer: false).Valid);
    }

    [Fact]
    public void It_runs_through_the_end_of_january_1_eastern()
    {
        var promo = PromoService.Christmas();

        Assert.True(PromoService.IsRunning(promo, new DateTime(2027, 1, 2, 4, 59, 59, DateTimeKind.Utc)));
        Assert.False(PromoService.IsRunning(promo, new DateTime(2027, 1, 2, 5, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2027, 1, 1), PromoService.LastDay(promo));
    }

    [Fact]
    public void Switching_the_code_off_ends_the_promo()
    {
        var promo = PromoService.Christmas();
        promo.Active = false;

        Assert.False(PromoService.IsRunning(promo, DuringPromo));
    }

    [Fact]
    public void The_signup_email_carries_the_code_and_its_terms()
    {
        var (subject, body) = EmailService.BuildEmailVerification(
            "https://shop.test/verify-email?token=abc", PromoService.Christmas());

        Assert.Contains("20% off", subject);
        Assert.Contains("XMAS20", body);
        Assert.Contains("20% off your first guitar, up to $100.", body);
        Assert.Contains("January 1", body);
        Assert.Contains("https://shop.test/verify-email?token=abc", body);
    }

    [Fact]
    public void Without_a_promo_the_signup_email_is_the_plain_one()
    {
        var (subject, body) = EmailService.BuildEmailVerification("https://shop.test/verify-email?token=abc", null);

        Assert.Equal("Verify Your Email - Luke's Guitar Shop", subject);
        Assert.DoesNotContain("XMAS20", body);
        Assert.DoesNotContain("One use per account", body);
    }
}
