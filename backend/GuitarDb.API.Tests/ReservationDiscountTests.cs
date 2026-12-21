using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class ReservationDiscountTests
{
    private const string Buyer = "64b000000000000000000001";
    private const string SomeoneElse = "64b000000000000000000002";

    private static readonly MyListing Listing = new() { Price = 1975m };

    private static Reservation Hold(Action<Reservation>? tweak = null)
    {
        var reservation = new Reservation
        {
            UserId = Buyer,
            Type = ReservationType.Hold,
            Status = ReservationStatus.Pending,
            AgreedPrice = 1975m
        };
        tweak?.Invoke(reservation);
        return reservation;
    }

    [Fact]
    public void A_guitar_nobody_holds_takes_a_code()
    {
        Assert.True(ReservationService.AllowsDiscountCode(Listing, null, Buyer));
    }

    [Fact]
    public void A_plain_hold_at_the_listing_price_takes_a_code()
    {
        Assert.True(ReservationService.AllowsDiscountCode(Listing, Hold(), Buyer));
    }

    [Fact]
    public void A_hold_below_the_listing_price_does_not()
    {
        Assert.False(ReservationService.AllowsDiscountCode(Listing, Hold(r => r.AgreedPrice = 1800m), Buyer));
    }

    [Fact]
    public void An_accepted_offer_does_not()
    {
        Assert.False(ReservationService.AllowsDiscountCode(
            Listing, Hold(r => r.Type = ReservationType.OfferAccepted), Buyer));
    }

    [Fact]
    public void A_hold_with_a_deposit_does_not()
    {
        Assert.False(ReservationService.AllowsDiscountCode(Listing, Hold(r => r.DepositRequired = true), Buyer));
        Assert.False(ReservationService.AllowsDiscountCode(
            Listing,
            Hold(r => { r.DepositPaidAmount = 200m; r.Status = ReservationStatus.DepositPaid; }),
            Buyer));
    }

    [Fact]
    public void A_hold_with_trade_in_credit_does_not()
    {
        Assert.False(ReservationService.AllowsDiscountCode(Listing, Hold(r => r.TradeInCredit = 500m), Buyer));
    }

    [Fact]
    public void Somebody_elses_hold_is_not_this_buyers_deal()
    {
        // Checkout refuses the purchase elsewhere; the code rule itself has no objection.
        Assert.True(ReservationService.AllowsDiscountCode(Listing, Hold(r => r.UserId = SomeoneElse), Buyer));
    }
}
