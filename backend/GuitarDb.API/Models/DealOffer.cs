using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

/// <summary>
/// One offer sent to a Reverb seller from the deal finder. Kept apart from the potential
/// buy it was sent on: that record holds only its latest offer and is deleted a few weeks
/// after it is dismissed, and the offer stats need every offer, for good.
/// </summary>
public class DealOffer
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    [BsonIgnoreIfNull]
    public string? Id { get; set; }

    [BsonElement("reverb_listing_id")]
    public long ReverbListingId { get; set; }

    [BsonElement("listing_title")]
    public string ListingTitle { get; set; } = string.Empty;

    [BsonElement("make")]
    public string? Make { get; set; }

    [BsonElement("reverb_link")]
    public string? ReverbLink { get; set; }

    /// <summary>The seller's asking price when the offer went out.</summary>
    [BsonElement("asking_price")]
    public decimal AskingPrice { get; set; }

    [BsonElement("offered_price")]
    public decimal OfferedPrice { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = "USD";

    /// <summary>The trusted sold median at the time, when the listing had one.</summary>
    [BsonElement("sold_median")]
    public decimal? SoldMedian { get; set; }

    [BsonElement("offered_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime OfferedAt { get; set; }

    public static DealOffer From(PotentialBuy buy, decimal price, DateTime at) => new()
    {
        ReverbListingId = buy.ReverbListingId,
        ListingTitle = buy.ListingTitle,
        Make = buy.Make,
        ReverbLink = buy.ReverbLink,
        AskingPrice = buy.Price,
        OfferedPrice = price,
        Currency = buy.Currency,
        SoldMedian = buy.PriceReliable ? buy.SoldMedian : null,
        OfferedAt = at,
    };
}
