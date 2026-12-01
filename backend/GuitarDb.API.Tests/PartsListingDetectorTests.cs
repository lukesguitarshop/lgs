using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class PartsListingDetectorTests
{
    [Theory]
    [InlineData("Fender American Standard Stratocaster Neck 1998")]
    [InlineData("Gibson Les Paul Standard Neck")]
    [InlineData("Gibson SG neck w/ tuners")]
    [InlineData("Fender Telecaster Neck Only")]
    [InlineData("1996 Fender Stratocaster Plus - NECK ONLY - rosewood")]
    [InlineData("Fender Custom Shop loaded neck 2012")]
    [InlineData("Gibson Burstbucker Pro Pickup Set")]
    [InlineData("Set of Fender Custom Shop Fat 50s pickups")]
    [InlineData("Gibson 490R / 498T pickups only")]
    [InlineData("Fender Highway 1 Stratocaster Neck 2008 - Rosewood")]
    [InlineData("Fender Strat American Standard Neck with Tuners 1995 - Rosewood")]
    [InlineData("American Vintage II 61 Complete Neck Fender Stratocaster 2026 New")]
    [InlineData("Used Fender Telecaster Vintage Noiseless Bridge Pickup NOS")]
    [InlineData("Fender Telecaster Loaded Body Road Worn Metallic Purple")]
    [InlineData("Gibson Melody Maker Project Husk 1965 - Cherry")]
    [InlineData("Used Fender Body only, Fender Jimi Hendrix Voodoo Stratocaster")]
    public void Titles_that_sell_a_part(string title)
    {
        Assert.True(PartsListingDetector.IsPartOnly(title, null));
    }

    [Theory]
    [InlineData("<p>This listing is for a 1998 Fender Stratocaster neck. Frets are in good shape.</p>")]
    [InlineData("<p>Up for sale is a Gibson Les Paul Studio neck pulled from a 2004.</p>")]
    [InlineData("<p>Neck only. No body, no hardware.</p>")]
    [InlineData("<p>Great condition.</p><p>Body is not included.</p>")]
    [InlineData("<p>Please note this is not a complete guitar.</p>")]
    [InlineData("<p>Selling a set of Gibson Burstbucker pickups. Full length leads.</p>")]
    [InlineData("<p>You are buying a pair of Seymour Duncan JB humbuckers.</p>")]
    [InlineData("<ul><li>Pickups only</li><li>Ships fast</li></ul>")]
    [InlineData("<p>This sale is for the pickups only, pulled from my 2015 Les Paul.</p>")]
    [InlineData("<p>For sale: just the neck.</p>")]
    public void Descriptions_that_sell_a_part(string description)
    {
        Assert.True(PartsListingDetector.IsPartOnly("Gibson Les Paul", description));
    }

    [Theory]
    [InlineData("Gibson Les Paul Standard 2015 Heritage Cherry")]
    [InlineData("Fender American Professional II Stratocaster with Maple Neck")]
    [InlineData("Fender Player Stratocaster Roasted Maple Neck")]
    [InlineData("Gibson Les Paul Classic 1960 Slim Taper Neck")]
    [InlineData("Gibson Les Paul Standard 50s Neck")]
    [InlineData("Gibson SG Standard - Headstock Repair - Broken Neck")]
    [InlineData("Gibson Les Paul Traditional w/ Lollar pickup set")]
    [InlineData("Fender Stratocaster 2010 Sunburst Lollar Pickups")]
    [InlineData("Gibson Les Paul Standard with Seymour Duncan pickups")]
    [InlineData("PRS Custom 24 Wide Thin Neck")]
    [InlineData("Ibanez RG550 Neck Through")]
    [InlineData("LOCAL PICKUP ONLY Gibson Les Paul Standard 2015")]
    [InlineData("Fender Stratocaster partscaster Squire body MIJ neck - gold")]
    [InlineData("Used Fender Gold-Green Sparkle Strat Partscaster - Genuine 1998 Fender Mexico Neck")]
    [InlineData("Used PRS 408 Solidbody Electric Guitar - 2020, Dark Cherry Burst, Pattern Neck")]
    [InlineData("Preowned PRS SE Bernie Marsden Signature Single-Cut w/ PRS Gig Bag - Sunburst (Upgraded Seymour Duncan Neck Pickup)")]
    [InlineData("Fender Telecaster - Desert Sand with TV jones power trim plus bridge pickup")]
    [InlineData("Fender STRATOCASTER 2015 - Alder Body")]
    public void Titles_that_are_guitars(string title)
    {
        Assert.False(PartsListingDetector.IsPartOnly(title, null));
    }

    [Theory]
    [InlineData("<p>Selling my 2015 Les Paul Standard. Neck is straight and the pickups sound great.</p>")]
    [InlineData("<p>The neck only has a few small dings on the back.</p>")]
    [InlineData("<p>Up for sale is my Stratocaster with a roasted maple neck.</p>")]
    [InlineData("<p>For sale Gibson Les Paul fat neck, plays great.</p>")]
    [InlineData("<p>Selling my Les Paul, neck pickup was swapped for a Duncan.</p>")]
    [InlineData("<p>This listing is for a Gibson Les Paul with Burstbucker pickups.</p>")]
    [InlineData("<p>Wear on the body only, the neck is clean.</p>")]
    [InlineData("<p>No body damage. Original pickups. Comes with the case.</p>")]
    [InlineData("<p>Upgraded with a set of Lollar pickups and a new nut.</p>")]
    [InlineData("<p>This is the best feeling neck I have played.</p>")]
    [InlineData("<p>Selling because I prefer a thinner neck.</p>")]
    [InlineData("<p>Selling this great guitar to fund a new neck for my partscaster.</p>")]
    [InlineData("<p>Local pickup only !</p>")]
    [InlineData("<p>Certain items may be too bulky for shipping and are thus noted as Local Pickup Only.</p>")]
    [InlineData("<p>This sale is for local pickup in Austin.</p>")]
    [InlineData("<p>Neck position is humbucker only.</p>")]
    [InlineData(null)]
    [InlineData("")]
    public void Descriptions_that_are_guitars(string? description)
    {
        Assert.False(PartsListingDetector.IsPartOnly("Gibson Les Paul Standard 2015", description));
    }
}
