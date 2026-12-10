using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

/// <summary>
/// "This visitor already counted for this source today." Short-lived, like
/// <see cref="ListingViewMark"/>: a unique index on (visitor, source) rejects the repeat,
/// and a TTL index clears the record once its day is over. The visitor key is a salted
/// hash with the day inside it, never an IP address.
/// </summary>
public class SiteVisitMark
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("visitor")]
    public string Visitor { get; set; } = string.Empty;

    [BsonElement("source")]
    public string Source { get; set; } = string.Empty;

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Visits that arrived from one source on one UTC day.</summary>
public class SiteVisitDay
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    /// <summary>yyyy-MM-dd, UTC.</summary>
    [BsonElement("day")]
    public string Day { get; set; } = string.Empty;

    /// <summary>A key from <see cref="Services.TrafficSources"/>: "tiktok", "direct", "reddit.com".</summary>
    [BsonElement("source")]
    public string Source { get; set; } = string.Empty;

    [BsonElement("count")]
    public long Count { get; set; }
}
