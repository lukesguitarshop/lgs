using GuitarDb.API.Services;

namespace GuitarDb.API.Tests;

public class ReceiptRulesTests
{
    [Fact]
    public void Type_comes_from_the_bytes_not_the_name()
    {
        Assert.Equal("application/pdf", ReceiptRules.TypeOf("%PDF-1.7 ..."u8)?.ContentType);
        Assert.Equal("image/jpeg", ReceiptRules.TypeOf(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 })?.ContentType);
        Assert.Null(ReceiptRules.TypeOf("<html><script>"u8));
        Assert.Null(ReceiptRules.TypeOf("<svg xmlns="u8));
        Assert.Null(ReceiptRules.TypeOf(default));
    }

    [Theory]
    [InlineData("reverb-26735789.pdf", "reverb-26735789.pdf")]
    [InlineData("page.html", "page.pdf")]
    [InlineData("C:\\receipts\\..\\a\"b\r\n.pdf", "ab.pdf")]
    [InlineData("../../x.pdf", "x.pdf")]
    [InlineData("", "receipt.pdf")]
    [InlineData(null, "receipt.pdf")]
    public void Names_are_cleaned(string? name, string expected) =>
        Assert.Equal(expected, ReceiptRules.SafeName(name, ".pdf"));

    [Fact]
    public void Long_names_are_cut() =>
        Assert.Equal(104, ReceiptRules.SafeName(new string('a', 300) + ".pdf", ".pdf").Length);
}
