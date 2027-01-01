using GuitarDb.API.Models.Reverb;
using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class GuitarSearchTests
{
    private static CspResponse Product(string title, string? category = "electric-guitars") =>
        new() { Title = title, RootCategorySlug = category };

    private static string[] Ranked(string text, params string[] titles) =>
        GuitarSearch.Rank(titles.Select(t => Product(t)), text).Select(p => p.Title).ToArray();

    [Fact]
    public void Plain_text_is_searched_as_typed()
    {
        var (primary, fallbacks) = GuitarSearch.BuildQueries("  Martin   D-18 ");

        Assert.Equal(new[] { "Martin D-18" }, primary);
        Assert.Empty(fallbacks);
    }

    [Theory]
    [InlineData("1996 Gibson Les Paul Studio", "Gibson Les Paul Studio")]
    [InlineData("Gibson SG Standard 1970s", "Gibson SG Standard")]
    public void A_year_is_searched_both_with_and_without(string text, string yearless)
    {
        Assert.Equal(new[] { yearless, text }, GuitarSearch.BuildQueries(text).Primary);
    }

    [Fact]
    public void A_year_on_its_own_is_still_searched()
    {
        Assert.Equal(new[] { "1959" }, GuitarSearch.BuildQueries("1959").Primary);
    }

    [Fact]
    public void Fallbacks_drop_the_color_then_a_word_at_a_time_but_never_down_to_the_brand()
    {
        var (_, fallbacks) = GuitarSearch.BuildQueries("Gibson Les Paul Studio 1996 wine red");

        Assert.Equal(new[] { "Gibson Les Paul Studio", "Gibson Les Paul", "Gibson Les" }, fallbacks);
    }

    [Theory]
    [InlineData("Fender Player Stratocaster", "electric-guitars", true)]
    [InlineData("Martin D-18", "acoustic-guitars", true)]
    [InlineData("Fender Player Jazz Bass", "bass-guitars", true)]
    [InlineData("Fender Stratocaster Knobs (3)", "parts", false)]
    [InlineData("Boss DS-1 Distortion", "effects-and-pedals", false)]
    [InlineData("Gibson Les Paul Case", null, false)]
    [InlineData("Gibson Les Paul Studio", null, true)]
    public void Only_guitars_and_basses_are_listed(string title, string? category, bool expected)
    {
        Assert.Equal(expected, GuitarSearch.IsGuitar(Product(title, category)));
    }

    [Fact]
    public void A_typed_year_puts_products_made_then_first_and_other_years_last()
    {
        Assert.Equal(
            new[] { "Gibson Les Paul Studio 1990 - 1997", "Gibson Les Paul Studio Dark", "Gibson Les Paul Studio (2024 - Present)", "Gibson Les Paul Studio 1998 - 2011" },
            Ranked("1996 gibson les paul studio",
                "Gibson Les Paul Studio (2024 - Present)", "Gibson Les Paul Studio 1998 - 2011",
                "Gibson Les Paul Studio 1990 - 1997", "Gibson Les Paul Studio Dark"));
    }

    [Fact]
    public void A_decade_ranks_the_same_way()
    {
        Assert.Equal(
            new[] { "Martin D-18 1970 - 1984", "Martin D-18 1946 - 1964" },
            Ranked("Martin D-18 1970s", "Martin D-18 1946 - 1964", "Martin D-18 1970 - 1984"));
    }

    [Fact]
    public void Without_a_year_Reverbs_order_stands()
    {
        var titles = new[] { "Martin D-18 1946 - 1964", "Martin D-18", "Martin D-18 1970 - 1984" };
        Assert.Equal(titles, Ranked("martin d-18", titles));
    }
}
