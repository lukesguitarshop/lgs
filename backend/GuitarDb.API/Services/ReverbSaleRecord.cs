using System.Globalization;
using System.Text;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.Services;

/// <summary>
/// A one-page PDF of what Reverb's order says about a sale, for the row's receipts. Reverb's API
/// has no receipt to download, so the page says it is the shop's own record.
/// </summary>
public static class ReverbSaleRecord
{
    private const int LineWidth = 80;

    public static byte[] Create(ReverbOrder order, DateTime now) => Pdf(Lines(order, now));

    public static List<string> Lines(ReverbOrder order, DateTime now)
    {
        var lines = new List<string> { "Luke's Guitar Shop - Reverb sale record", "" };
        void Text(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) lines.AddRange(Wrap($"{label,-22}{value.Trim()}"));
        }
        void Money(string label, ReverbMoney? money, bool evenZero = false)
        {
            if (money?.Value is { } value && (value != 0 || evenZero))
                lines.Add($"{label,-34}{value.ToString("N2", CultureInfo.InvariantCulture),12} {money.Currency}");
        }
        string? Day(DateTimeOffset? at) =>
            at == null ? null : ShopCalendar.DayOf(at.Value.UtcDateTime).ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

        Text("Order", order.OrderNumber);
        Text("Item", order.Title);
        if (order.Quantity > 1) Text("Quantity", order.Quantity.ToString());
        Text("Sold", Day(order.CreatedAt));
        Text("Paid", Day(order.PaidAt));
        Text("Buyer", order.BuyerName);
        Text("Buyer's state", ReverbSaleRules.StateOf(order.ShippingAddress));
        Text("Tracking", $"{order.ShippingProvider} {order.ShippingCode}");

        lines.AddRange(["", "Paid by the buyer"]);
        Money("  Item", order.AmountProductSubtotal ?? order.AmountProduct, true);
        Money("  Shipping", order.Shipping, true);
        Money(order.TaxResponsibleParty == "reverb" ? "  Sales tax (remitted by Reverb)" : "  Sales tax", order.Tax);
        Money("  Total", order.Total, true);

        lines.AddRange(["", "Taken out by Reverb"]);
        Money("  Selling fee", order.SellingFee);
        Money("  Payment processing fee", order.CheckoutFee);
        Money("  Affirm promotion fee", order.AffirmFee);
        Money("  Tax on fees", order.TaxOnFees);
        Money("  Shipping label", order.LabelFee);

        lines.Add("");
        Money("Payout to the shop", order.Payout, true);
        lines.AddRange(["", "", $"Made on {Day(new DateTimeOffset(now, TimeSpan.Zero))} by lukesguitarshop.com from Reverb's order data.",
            "This is the shop's own record, not a document issued by Reverb."]);
        return lines;
    }

    private static IEnumerable<string> Wrap(string text)
    {
        for (var first = true; ; first = false)
        {
            var line = first ? text : new string(' ', 22) + text;
            if (line.Length <= LineWidth) { yield return line; yield break; }
            var cut = line.LastIndexOf(' ', LineWidth);
            if (cut <= 22) cut = LineWidth;
            yield return line[..cut];
            text = line[cut..].TrimStart();
        }
    }

    /// <summary>Plain lines in Courier, one of the fonts every PDF reader has built in.</summary>
    private static byte[] Pdf(IEnumerable<string> lines)
    {
        var content = "BT /F1 10 Tf 14 TL 60 730 Td\n"
            + string.Concat(lines.Select(l => $"({Escape(l)}) Tj T*\n")) + "ET";
        string[] objects =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 4 0 R >> >> >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream"
        ];

        // Latin-1 throughout, so a character is a byte and the offsets below are right.
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    private static string Escape(string text)
    {
        var plain = text.Replace('\u2019', '\'').Replace('\u2018', '\'').Replace('\u201C', '"').Replace('\u201D', '"')
            .Replace('\u2013', '-').Replace('\u2014', '-');
        var safe = new string(plain.Select(c => c is >= ' ' and <= '~' or >= '\u00A0' and <= '\u00FF' ? c : '?').ToArray());
        return safe.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
    }
}
