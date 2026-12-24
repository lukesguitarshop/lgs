using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

/// <summary>The deal finder's shop-wide settings: a single document, edited on its Settings page.</summary>
public class DealFinderSettings
{
    public const string SingletonId = "deal_finder";
    public const string DefaultOfferMessage = "Hope this works. Merry Christmas :)";
    public const int MaxOfferMessageLength = 1000;

    [BsonId]
    public string Id { get; set; } = SingletonId;

    /// <summary>Sent to the seller with every Reverb offer. Empty sends offers without a message.</summary>
    [BsonElement("offer_message")]
    public string OfferMessage { get; set; } = DefaultOfferMessage;
}
