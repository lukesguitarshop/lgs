using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

/// <summary>
/// One order from eBay's own Orders report, which the owner drops on the eBay orders tab. The
/// buyer's name, address, phone and email are never sent to the site, so they are not here.
/// </summary>
[BsonIgnoreExtraElements]
public class EbayOrder
{
    /// <summary>eBay's order number ("10-15633-08576"). A later report replaces the order.</summary>
    [BsonId]
    public string OrderNumber { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("quantity")]
    public int Quantity { get; set; } = 1;

    /// <summary>The shop day it sold, as midnight UTC.</summary>
    [BsonElement("sold_on")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime SoldOn { get; set; }

    /// <summary>What the buyer paid for the items, before shipping and sales tax.</summary>
    [BsonElement("price")]
    public decimal Price { get; set; }

    [BsonElement("shipping")]
    public decimal Shipping { get; set; }

    /// <summary>How much of price and shipping went back to the buyer. Sales tax is left out.</summary>
    [BsonElement("refunded")]
    public decimal Refunded { get; set; }

    [BsonElement("buyer")]
    [BsonIgnoreIfNull]
    public string? Buyer { get; set; }

    [BsonElement("buyer_state")]
    [BsonIgnoreIfNull]
    public string? BuyerState { get; set; }

    [BsonElement("item_number")]
    [BsonIgnoreIfNull]
    public string? ItemNumber { get; set; }

    /// <summary>The shop listing it was made from: the site's eBay export puts its id in Custom Label.</summary>
    [BsonElement("listing_id")]
    [BsonIgnoreIfNull]
    public string? ListingId { get; set; }

    [BsonElement("ship_by")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? ShipBy { get; set; }

    [BsonElement("shipped_on")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? ShippedOn { get; set; }

    [BsonElement("carrier")]
    [BsonIgnoreIfNull]
    public string? Carrier { get; set; }

    [BsonElement("tracking")]
    [BsonIgnoreIfNull]
    public string? Tracking { get; set; }

    [BsonElement("imported_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime ImportedAt { get; set; }
}
