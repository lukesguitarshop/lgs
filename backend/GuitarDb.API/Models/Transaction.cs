using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

[BsonIgnoreExtraElements]
public class Transaction
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("date")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime Date { get; set; }

    [BsonElement("guitar_name")]
    public string GuitarName { get; set; } = string.Empty;

    [BsonElement("listing_id")]
    [BsonIgnoreIfNull]
    public string? ListingId { get; set; }

    [BsonElement("purchase_price")]
    [BsonIgnoreIfNull]
    public decimal? PurchasePrice { get; set; }

    [BsonElement("transaction_type")]
    public string TransactionType { get; set; } = string.Empty; // "sold" or "traded"

    [BsonElement("sold_via")]
    [BsonIgnoreIfNull]
    public string? SoldVia { get; set; } // "Reverb", "Cash", "PayPal", "eBay", "Venmo"

    [BsonElement("trade_for")]
    [BsonIgnoreIfNull]
    public List<string>? TradeFor { get; set; }

    [BsonElement("revenue")]
    [BsonIgnoreIfNull]
    public decimal? Revenue { get; set; }

    [BsonElement("shipping_cost")]
    [BsonIgnoreIfNull]
    public decimal? ShippingCost { get; set; }

    [BsonElement("profit")]
    [BsonIgnoreIfNull]
    public decimal? Profit { get; set; }

    [BsonElement("tracking_carrier")]
    [BsonIgnoreIfNull]
    public string? TrackingCarrier { get; set; }

    [BsonElement("tracking_number")]
    [BsonIgnoreIfNull]
    public string? TrackingNumber { get; set; }

    /// <summary>The Reverb order this sale was filled from, if it was.</summary>
    [BsonElement("reverb_order_number")]
    [BsonIgnoreIfNull]
    public string? ReverbOrderNumber { get; set; }

    /// <summary>
    /// When the site or the owner marked this row sold. Set as it becomes sold, not on later
    /// edits, and missing on rows sold before the field existed, so those never look new.
    /// Reverb sales have none: their order says when.
    /// </summary>
    [BsonElement("sold_recorded_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? SoldRecordedAt { get; set; }

    /// <summary>When the Reverb sale record was attached, so one the admin deletes stays deleted.</summary>
    [BsonElement("sale_record_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? SaleRecordAt { get; set; }

    // === Records for the books ===
    // Kept for taxes and cross-checking only. Nothing here feeds Revenue, Profit or any total.

    /// <summary>The day the guitar was bought. <see cref="Date"/> becomes the sale date once it sells.</summary>
    [BsonElement("purchase_date")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? PurchaseDate { get; set; }

    [BsonElement("purchase_source")]
    [BsonIgnoreIfNull]
    public string? PurchaseSource { get; set; } // "Reverb", "PayPal", "Trade"...

    /// <summary>Order or payment number, so the purchase can be found again.</summary>
    [BsonElement("purchase_reference")]
    [BsonIgnoreIfNull]
    public string? PurchaseReference { get; set; }

    /// <summary>What PurchasePrice is made of, e.g. "$1,000 + $23.76 label".</summary>
    [BsonElement("cost_notes")]
    [BsonIgnoreIfNull]
    public string? CostNotes { get; set; }

    /// <summary>What the buyer paid before fees and sales tax, or a trade's agreed value.</summary>
    [BsonElement("sale_price")]
    [BsonIgnoreIfNull]
    public decimal? SalePrice { get; set; }

    [BsonElement("sale_fees")]
    [BsonIgnoreIfNull]
    public decimal? SaleFees { get; set; }

    /// <summary>Sales tax the shop itself collected and owes the state; never part of Revenue.</summary>
    [BsonElement("sales_tax_collected")]
    [BsonIgnoreIfNull]
    public decimal? SalesTaxCollected { get; set; }

    [BsonElement("buyer_state")]
    [BsonIgnoreIfNull]
    public string? BuyerState { get; set; }

    // True when an order auto-created/updated this transaction and the admin
    // still needs to fill in payout details (revenue, shipping, fees, etc.).
    [BsonElement("needs_review")]
    public bool NeedsReview { get; set; } = false;

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updated_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Changes the type, keeping <see cref="SoldRecordedAt"/> in step.</summary>
    public void ChangeType(string type, DateTime now)
    {
        if (type != "sold") SoldRecordedAt = null;
        else if (TransactionType != "sold") SoldRecordedAt = now;
        TransactionType = type;
    }
}
