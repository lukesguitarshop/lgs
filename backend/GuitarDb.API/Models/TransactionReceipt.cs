using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

/// <summary>
/// A receipt kept with a transaction or an extra expense. The file lives in the database rather than the shop's
/// storage bucket because everything in that bucket is public.
/// </summary>
[BsonIgnoreExtraElements]
public class TransactionReceipt
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    /// <summary>The transaction or extra expense it belongs to. The stored name predates expense receipts.</summary>
    [BsonElement("transaction_id")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string OwnerId { get; set; } = string.Empty;

    [BsonElement("file_name")]
    public string FileName { get; set; } = string.Empty;

    [BsonElement("content_type")]
    public string ContentType { get; set; } = string.Empty;

    [BsonElement("size")]
    public long Size { get; set; }

    [BsonElement("uploaded_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("data")]
    public byte[] Data { get; set; } = [];
}
