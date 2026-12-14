using System.Globalization;
using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

/// <summary>One line of a merch cart once it has been priced from the catalogue.</summary>
public record MerchLine(
    string ProductId,
    string ProductName,
    long SyncVariantId,
    long CatalogVariantId,
    string VariantLabel,
    string? ImageUrl,
    decimal UnitPrice,
    string Currency,
    int Quantity)
{
    public string Title => string.IsNullOrEmpty(VariantLabel) ? ProductName : $"{ProductName} — {VariantLabel}";
    public decimal LineTotal => UnitPrice * Quantity;
}

/// <summary>A merch line as it rides on the Stripe session between payment and the order.</summary>
public record MerchSessionItem(long SyncVariantId, int Quantity, long UnitPriceCents);

/// <summary>
/// The parts of selling merch that are plain arithmetic and text handling, kept apart
/// from the database and from Printful so they can be tested on their own.
/// </summary>
public static class MerchRules
{
    /// <summary>More of one shirt than this in a single order is a typo or a bulk order to talk about.</summary>
    public const int MaxQuantityPerLine = 10;

    /// <summary>Keeps the item list inside Stripe's 500-character metadata value.</summary>
    public const int MaxLines = 15;

    /// <summary>"Black / M", from whichever of the two the variant has.</summary>
    public static string VariantLabel(string? color, string? size)
    {
        var parts = new[] { color, size }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim());
        return string.Join(" / ", parts);
    }

    /// <summary>
    /// Colour and size for a variant. Printful states them outright on most variants; on
    /// the rest they are only in the name, which reads "Product name - Black / M" (or
    /// just "Product name - M" for a product with one colour).
    /// </summary>
    public static (string Color, string Size) ColorAndSize(string? color, string? size, string? variantName, string? productName)
    {
        var c = (color ?? "").Trim();
        var s = (size ?? "").Trim();
        if (c.Length > 0 || s.Length > 0) return (c, s);

        var name = (variantName ?? "").Trim();
        var product = (productName ?? "").Trim();
        string tail;
        if (product.Length > 0 && name.StartsWith(product, StringComparison.OrdinalIgnoreCase))
        {
            tail = name[product.Length..];
        }
        else
        {
            var dash = name.LastIndexOf(" - ", StringComparison.Ordinal);
            tail = dash >= 0 ? name[(dash + 3)..] : "";
        }

        tail = tail.Trim().TrimStart('-', '–', '—', '/').Trim();
        if (tail.Length == 0) return ("", "");

        var slash = tail.LastIndexOf('/');
        return slash < 0
            ? ("", tail)
            : (tail[..slash].Trim(), tail[(slash + 1)..].Trim());
    }

    /// <summary>
    /// Sizes in the order a shopper expects (S before M before L), not alphabetical.
    /// Anything unrecognised sorts after the known sizes, in its own alphabetical order.
    /// </summary>
    public static int SizeRank(string? size)
    {
        var index = Array.IndexOf(SizeOrder, (size ?? "").Trim().ToUpperInvariant());
        return index < 0 ? SizeOrder.Length : index;
    }

    private static readonly string[] SizeOrder =
    {
        "XXS", "2XS", "XS", "S", "M", "L", "XL", "XXL", "2XL", "XXXL", "3XL", "4XL", "5XL", "6XL"
    };

    /// <summary>
    /// Whether an order to this country ships free to the buyer, with the shop paying
    /// Printful's shipping itself. <paramref name="freeCountries"/> is a comma-separated
    /// list of two-letter codes ("US" or "US,CA"); "*" means everywhere, empty means nowhere.
    /// </summary>
    public static bool ShipsFree(string? countryCode, string? freeCountries)
    {
        var country = (countryCode ?? "").Trim();
        if (country.Length == 0) return false;

        return (freeCountries ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(c => c == "*" || c.Equals(country, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The "was" price to show struck through, or null when there is none worth showing:
    /// it has to be above every size's current price, or it is not a saving.
    /// </summary>
    public static decimal? CompareAtPrice(MerchProduct product)
    {
        if (product.CompareAtPrice is not { } was || product.Variants.Count == 0) return null;
        return was > product.Variants.Max(v => v.RetailPrice) ? was : null;
    }

    public static int ClampQuantity(int quantity) => Math.Clamp(quantity, 1, MaxQuantityPerLine);

    public static long ToCents(decimal amount) =>
        (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    /// <summary>"12345:2:2900,12346:1:4500" — variant, quantity, unit price in cents.</summary>
    public static string EncodeSessionItems(IEnumerable<MerchLine> lines) =>
        string.Join(",", lines.Select(l => string.Create(CultureInfo.InvariantCulture,
            $"{l.SyncVariantId}:{l.Quantity}:{ToCents(l.UnitPrice)}")));

    /// <summary>
    /// Reads the item list back off a paid session. A piece that does not parse is
    /// dropped rather than guessed at; the caller compares the result with what was paid.
    /// </summary>
    public static List<MerchSessionItem> DecodeSessionItems(string? encoded)
    {
        var result = new List<MerchSessionItem>();
        if (string.IsNullOrWhiteSpace(encoded)) return result;

        foreach (var piece in encoded.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = piece.Split(':');
            if (fields.Length != 3) continue;
            if (!long.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var variantId)) continue;
            if (!int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var quantity)) continue;
            if (!long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out var cents)) continue;
            if (variantId <= 0 || quantity <= 0 || cents < 0) continue;

            result.Add(new MerchSessionItem(variantId, quantity, cents));
        }

        return result;
    }

    /// <summary>
    /// The carrier name the rest of the site uses for tracking links ("UPS", "USPS",
    /// "FedEx", "DHL"), from whatever Printful calls it ("USPS", "FEDEX", "DHL_EXPRESS").
    /// An unknown carrier is passed through as written.
    /// </summary>
    public static string NormalizeCarrier(string? carrier)
    {
        var raw = (carrier ?? "").Trim();
        var upper = raw.ToUpperInvariant();
        if (upper.Contains("UPS") && !upper.Contains("USPS")) return "UPS";
        if (upper.Contains("USPS")) return "USPS";
        if (upper.Contains("FEDEX")) return "FedEx";
        if (upper.Contains("DHL")) return "DHL";
        return raw;
    }

    /// <summary>What the shop keeps on a merch order: what the buyer paid less what Printful charged.</summary>
    public static decimal? Profit(Order order) =>
        order.Printful?.Cost is decimal cost ? order.TotalAmount - cost : null;
}
