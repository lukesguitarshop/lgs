using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class MerchRulesTests
{
    private static MerchLine Line(long variantId, int quantity, decimal price) =>
        new("64b000000000000000000001", "Logo Tee", variantId, variantId + 1000, "Black / M", null, price, "USD", quantity);

    // ---- Variant labels ----

    [Theory]
    [InlineData("Black", "M", "Black / M")]
    [InlineData("", "M", "M")]
    [InlineData("Black", "", "Black")]
    [InlineData(null, null, "")]
    [InlineData(" Navy ", " XL ", "Navy / XL")]
    public void VariantLabel_joins_whichever_parts_exist(string? color, string? size, string expected)
    {
        Assert.Equal(expected, MerchRules.VariantLabel(color, size));
    }

    [Fact]
    public void ColorAndSize_prefers_what_Printful_states_outright()
    {
        Assert.Equal(("Black", "M"), MerchRules.ColorAndSize("Black", "M", "Logo Tee - White / S", "Logo Tee"));
    }

    [Theory]
    [InlineData("Logo Tee - Black / M", "Logo Tee", "Black", "M")]
    [InlineData("Logo Tee / Black / M", "Logo Tee", "Black", "M")]
    [InlineData("Logo Tee - M", "Logo Tee", "", "M")]
    [InlineData("Logo Tee - Heather Grey / 2XL", "Logo Tee", "Heather Grey", "2XL")]
    // A product renamed in Printful after its variants were made: fall back to the last dash.
    [InlineData("Old Name - Black / M", "Logo Tee", "Black", "M")]
    // A hyphenated product name must not be split on its own hyphen.
    [InlineData("Lo-Fi Tee - Black / L", "Lo-Fi Tee", "Black", "L")]
    [InlineData("Logo Tee", "Logo Tee", "", "")]
    public void ColorAndSize_falls_back_to_the_variant_name(string variantName, string productName, string color, string size)
    {
        Assert.Equal((color, size), MerchRules.ColorAndSize(null, "", variantName, productName));
    }

    [Fact]
    public void Sizes_sort_the_way_a_shopper_expects()
    {
        var sizes = new[] { "XL", "S", "3XL", "M", "One size", "L", "2XL", "XS" };
        var sorted = sizes.OrderBy(MerchRules.SizeRank).ThenBy(s => s).ToArray();
        Assert.Equal(new[] { "XS", "S", "M", "L", "XL", "2XL", "3XL", "One size" }, sorted);
    }

    // ---- Free shipping ----

    [Theory]
    [InlineData("US", "US", true)]
    [InlineData("us", "US", true)]
    [InlineData("CA", "US", false)]
    [InlineData("CA", "US, CA", true)]
    [InlineData("DE", "*", true)]
    [InlineData("US", "", false)]
    [InlineData("US", null, false)]
    [InlineData("", "*", false)]
    [InlineData(null, "US", false)]
    public void Shipping_is_free_only_to_the_listed_countries(string? country, string? freeCountries, bool expected)
    {
        Assert.Equal(expected, MerchRules.ShipsFree(country, freeCountries));
    }

    // ---- Regular ("was") price ----

    [Theory]
    [InlineData(30, 20, 20, 30)]      // a real saving is shown
    [InlineData(20, 20, 20, null)]    // same as the price: nothing to show
    [InlineData(22, 20, 24, null)]    // below the dearest size: not a saving on that size
    [InlineData(null, 20, 20, null)]
    public void Regular_price_is_shown_only_above_every_current_price(int? was, int low, int high, int? expected)
    {
        var product = new MerchProduct
        {
            CompareAtPrice = was,
            Variants = { new MerchVariant { RetailPrice = low }, new MerchVariant { RetailPrice = high } }
        };

        Assert.Equal((decimal?)expected, MerchRules.CompareAtPrice(product));
    }

    // ---- Quantities and money ----

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(4, 4)]
    [InlineData(500, MerchRules.MaxQuantityPerLine)]
    public void Quantity_is_kept_within_bounds(int asked, int expected)
    {
        Assert.Equal(expected, MerchRules.ClampQuantity(asked));
    }

    [Theory]
    [InlineData("29.00", 2900)]
    [InlineData("4.69", 469)]
    [InlineData("19.995", 2000)]
    [InlineData("0", 0)]
    public void ToCents_rounds_to_whole_cents(string amount, long expected)
    {
        Assert.Equal(expected, MerchRules.ToCents(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
    }

    // ---- The item list that rides on the Stripe session ----

    [Fact]
    public void Session_items_survive_the_round_trip()
    {
        var encoded = MerchRules.EncodeSessionItems(new[] { Line(4012345678, 2, 29m), Line(4012345679, 1, 44.5m) });

        Assert.Equal("4012345678:2:2900,4012345679:1:4450", encoded);
        Assert.Equal(
            new[] { new MerchSessionItem(4012345678, 2, 2900), new MerchSessionItem(4012345679, 1, 4450) },
            MerchRules.DecodeSessionItems(encoded));
    }

    [Fact]
    public void The_largest_allowed_cart_fits_in_a_Stripe_metadata_value()
    {
        // Stripe refuses a metadata value over 500 characters, which would lose the sale
        // at the moment of payment. Printful ids are ten digits today; allow for more.
        var lines = Enumerable.Range(0, MerchRules.MaxLines)
            .Select(i => Line(999_999_999_999 - i, MerchRules.MaxQuantityPerLine, 9999.99m));

        Assert.True(MerchRules.EncodeSessionItems(lines).Length <= 500);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nonsense")]
    public void Decoding_nothing_gives_nothing(string? encoded)
    {
        Assert.Empty(MerchRules.DecodeSessionItems(encoded));
    }

    [Fact]
    public void Decoding_drops_pieces_that_do_not_parse_and_keeps_the_rest()
    {
        var items = MerchRules.DecodeSessionItems("123:1:2900,abc:1:100,456:0:100,789:2,-5:1:100,321:3:1500");

        Assert.Equal(new[] { new MerchSessionItem(123, 1, 2900), new MerchSessionItem(321, 3, 1500) }, items);
    }

    // ---- Carriers ----

    [Theory]
    [InlineData("USPS", "USPS")]
    [InlineData("usps", "USPS")]
    [InlineData("UPS", "UPS")]
    [InlineData("UPS_GROUND", "UPS")]
    [InlineData("FEDEX", "FedEx")]
    [InlineData("FedEx SmartPost", "FedEx")]
    [InlineData("DHL_EXPRESS", "DHL")]
    [InlineData("Royal Mail", "Royal Mail")]
    [InlineData(null, "")]
    public void Carriers_are_named_the_way_the_rest_of_the_site_names_them(string? fromPrintful, string expected)
    {
        Assert.Equal(expected, MerchRules.NormalizeCarrier(fromPrintful));
    }

    // ---- Profit ----

    [Fact]
    public void Profit_is_what_the_buyer_paid_less_what_Printful_charged()
    {
        var order = new Order { TotalAmount = 33.69m, Printful = new PrintfulFulfillment { Cost = 18.24m } };
        Assert.Equal(15.45m, MerchRules.Profit(order));
    }

    [Fact]
    public void Profit_is_unknown_until_Printful_has_priced_the_order()
    {
        Assert.Null(MerchRules.Profit(new Order { TotalAmount = 33.69m, Printful = new PrintfulFulfillment() }));
        Assert.Null(MerchRules.Profit(new Order { TotalAmount = 33.69m }));
    }

    // ---- Printful statuses ----

    [Theory]
    [InlineData(PrintfulStatus.NotSubmitted, true)]
    [InlineData(PrintfulStatus.SubmitFailed, true)]
    [InlineData(PrintfulStatus.Submitting, false)]
    [InlineData(PrintfulStatus.Pending, false)]
    [InlineData(PrintfulStatus.Fulfilled, false)]
    public void Only_an_order_that_never_reached_Printful_can_be_sent(string status, bool canSubmit)
    {
        Assert.Equal(canSubmit, PrintfulStatus.CanSubmit(status));
    }

    [Theory]
    [InlineData(PrintfulStatus.Draft, true)]
    [InlineData(PrintfulStatus.Pending, true)]
    [InlineData(PrintfulStatus.InProcess, true)]
    [InlineData(PrintfulStatus.OnHold, true)]
    [InlineData(PrintfulStatus.Partial, true)]
    [InlineData(PrintfulStatus.Fulfilled, false)]
    [InlineData(PrintfulStatus.Canceled, false)]
    [InlineData(PrintfulStatus.Failed, false)]
    [InlineData(PrintfulStatus.SubmitFailed, false)]
    public void Only_unfinished_Printful_orders_are_worth_asking_about(string status, bool open)
    {
        Assert.Equal(open, PrintfulStatus.IsOpen(status));
    }
}
