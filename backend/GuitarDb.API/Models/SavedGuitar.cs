using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

/// <summary>
/// A guitar saved from the admin lookup tool: the Reverb product it is, what it was bought
/// for and what to list it at. Separate from Finances - saving one records no transaction.
/// </summary>
[BsonIgnoreExtraElements]
public class SavedGuitar
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("product_id")]
    public string ProductId { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("image_url")]
    public string? ImageUrl { get; set; }

    /// <summary>Everything paid to get it, tax and shipping included.</summary>
    [BsonElement("bought_for")]
    public decimal? BoughtFor { get; set; }

    [BsonElement("list_at")]
    public decimal? ListAt { get; set; }

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
