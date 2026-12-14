using GuitarDb.API.Models;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class PrintfulAddressTests
{
    private static OrderShippingAddress Address(string state = "Ohio", string country = "United States") => new()
    {
        FullName = " Pat Example ",
        Line1 = "123 Main Street",
        Line2 = " ",
        City = "Westerville",
        State = state,
        PostalCode = "43082",
        Country = country
    };

    [Theory]
    [InlineData("United States", "US")]
    [InlineData("USA", "US")]
    [InlineData("us", "US")]
    [InlineData("Canada", "CA")]
    [InlineData("United Kingdom", "GB")]
    public void Country_names_and_codes_resolve(string typed, string expected)
    {
        Assert.Equal(expected, PrintfulAddress.CountryCode(typed));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Narnia")]
    public void An_unknown_country_is_not_guessed(string? typed)
    {
        Assert.Null(PrintfulAddress.CountryCode(typed));
    }

    [Theory]
    [InlineData("US", "Ohio", "OH")]
    [InlineData("US", "ohio", "OH")]
    [InlineData("US", " OH ", "OH")]
    [InlineData("US", "oh", "OH")]
    [InlineData("US", "New York", "NY")]
    [InlineData("US", "Washington D.C.", "DC")]
    [InlineData("US", "Puerto Rico", "PR")]
    [InlineData("CA", "Ontario", "ON")]
    [InlineData("CA", "Québec", "QC")]
    [InlineData("CA", "bc", "BC")]
    [InlineData("AU", "New South Wales", "NSW")]
    [InlineData("AU", "vic", "VIC")]
    public void States_resolve_from_names_or_codes(string country, string typed, string expected)
    {
        Assert.Equal(expected, PrintfulAddress.StateCode(country, typed));
    }

    [Theory]
    [InlineData("US", "Ohoi")]
    [InlineData("US", "")]
    [InlineData("US", "ON")]
    [InlineData("CA", "Ohio")]
    public void A_state_that_cannot_be_read_is_refused_where_one_is_required(string country, string typed)
    {
        Assert.Null(PrintfulAddress.StateCode(country, typed));
    }

    [Theory]
    [InlineData("GB", "Greater London", "Greater London")]
    [InlineData("DE", "", "")]
    public void Other_countries_pass_the_state_through(string country, string typed, string expected)
    {
        Assert.Equal(expected, PrintfulAddress.StateCode(country, typed));
    }

    [Fact]
    public void A_readable_address_becomes_a_Printful_recipient()
    {
        var (recipient, error) = PrintfulAddress.ToRecipient(Address(), " pat@example.com ");

        Assert.Null(error);
        Assert.NotNull(recipient);
        Assert.Equal("Pat Example", recipient!.Name);
        Assert.Equal("123 Main Street", recipient.Address1);
        Assert.Null(recipient.Address2);
        Assert.Equal("OH", recipient.StateCode);
        Assert.Equal("US", recipient.CountryCode);
        Assert.Equal("43082", recipient.Zip);
        Assert.Equal("pat@example.com", recipient.Email);
    }

    [Fact]
    public void A_country_without_states_sends_no_state_code()
    {
        var (recipient, error) = PrintfulAddress.ToRecipient(Address(state: "", country: "Germany"), null);

        Assert.Null(error);
        Assert.Null(recipient!.StateCode);
        Assert.Equal("DE", recipient.CountryCode);
    }

    [Fact]
    public void An_unreadable_state_gives_the_buyer_something_to_fix()
    {
        var (recipient, error) = PrintfulAddress.ToRecipient(Address(state: "Ohoi"), null);

        Assert.Null(recipient);
        Assert.Contains("state", error);
    }

    [Fact]
    public void An_unreadable_country_gives_the_buyer_something_to_fix()
    {
        var (recipient, error) = PrintfulAddress.ToRecipient(Address(country: "Narnia"), null);

        Assert.Null(recipient);
        Assert.Contains("country", error);
    }
}
