using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

/// <summary>
/// A print-on-demand product (a shirt, a hoodie) as it is sold on the site. The design and
/// the retail prices are made in Printful; "Sync from Printful" in the admin copies them
/// here. Nothing is stocked: each sale is sent to Printful, which prints and ships it.
/// </summary>
[BsonIgnoreExtraElements]
public class MerchProduct
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    /// <summary>Printful's id for the product in the shop's Printful store.</summary>
    [BsonElement("printful_product_id")]
    public long PrintfulProductId { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Written in the admin; a sync never touches it.</summary>
    [BsonElement("description")]
    [BsonIgnoreIfNull]
    public string? Description { get; set; }

    [BsonElement("thumbnail_url")]
    [BsonIgnoreIfNull]
    public string? ThumbnailUrl { get; set; }

    /// <summary>
    /// Whether shoppers can see and buy it. New products arrive hidden so nothing goes
    /// on sale before the shop has looked at it; a sync never changes this.
    /// </summary>
    /// <summary>
    /// The price this item usually sells for, set by the shop, shown struck through beside
    /// the current price when it is higher. Not from Printful, so a sync leaves it alone.
    /// </summary>
    [BsonElement("compare_at_price")]
    [BsonIgnoreIfNull]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal? CompareAtPrice { get; set; }

    [BsonElement("active")]
    public bool Active { get; set; }

    [BsonElement("variants")]
    public List<MerchVariant> Variants { get; set; } = new();

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("synced_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime SyncedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One buyable size and colour of a product.</summary>
[BsonIgnoreExtraElements]
public class MerchVariant
{
    /// <summary>Printful's id for this variant in the shop's store. What an order line names.</summary>
    [BsonElement("printful_sync_variant_id")]
    public long PrintfulSyncVariantId { get; set; }

    /// <summary>Printful's catalogue id for the blank garment. What a shipping quote names.</summary>
    [BsonElement("printful_catalog_variant_id")]
    public long PrintfulCatalogVariantId { get; set; }

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("size")]
    public string Size { get; set; } = string.Empty;

    [BsonElement("color")]
    public string Color { get; set; } = string.Empty;

    /// <summary>What the shopper pays, as set on the product in Printful.</summary>
    [BsonElement("retail_price")]
    public decimal RetailPrice { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = "USD";

    [BsonElement("image_url")]
    [BsonIgnoreIfNull]
    public string? ImageUrl { get; set; }

    [BsonElement("sku")]
    [BsonIgnoreIfNull]
    public string? Sku { get; set; }
}
