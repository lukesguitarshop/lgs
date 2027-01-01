using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

/// <summary>Something that happened in the shop that the owner should hear about.</summary>
public class OwnerAlert
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    /// <summary>
    /// Names the event ("order:65f…"), unique in the collection. Two paths can record the
    /// same order (success page and webhook), and the owner must hear about it once.
    /// </summary>
    [BsonElement("key")]
    public string Key { get; set; } = string.Empty;

    [BsonElement("type")]
    public string Type { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("body")]
    public string Body { get; set; } = string.Empty;

    /// <summary>Path on the site to open, e.g. "/messages/65f…".</summary>
    [BsonElement("path")]
    public string Path { get; set; } = "/admin";

    [BsonElement("read_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? ReadAt { get; set; }

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class OwnerAlertType
{
    public const string Order = "order";
    public const string Offer = "offer";
    public const string Message = "message";
    public const string TradeIn = "trade_in";
    public const string Hold = "hold";
    public const string Brief = "brief";
}

/// <summary>A phone or browser the owner turned pop-ups on for (a Web Push subscription).</summary>
public class PushDevice
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("endpoint")]
    public string Endpoint { get; set; } = string.Empty;

    [BsonElement("p256dh")]
    public string P256dh { get; set; } = string.Empty;

    [BsonElement("auth")]
    public string Auth { get; set; } = string.Empty;

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A card on the owner's task board.</summary>
public class OwnerTask
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("notes")]
    public string Notes { get; set; } = string.Empty;

    [BsonElement("status")]
    public string Status { get; set; } = OwnerTaskStatus.Todo;

    /// <summary>A calendar day, "yyyy-MM-dd", so no time zone can move it.</summary>
    [BsonElement("due_date")]
    public string? DueDate { get; set; }

    [BsonElement("path")]
    public string? Path { get; set; }

    /// <summary>The Gmail link of the email it came from.</summary>
    [BsonElement("email")]
    [BsonIgnoreIfNull]
    public string? Email { get; set; }

    [BsonElement("source")]
    public string Source { get; set; } = OwnerTaskSource.Owner;

    /// <summary>
    /// What an automatic task is about ("order:65f…"), unique. The owner's own tasks have
    /// none. The brief can tick those off with proof, and nothing more.
    /// </summary>
    [BsonElement("key")]
    [BsonIgnoreIfNull]
    public string? Key { get; set; }

    /// <summary>
    /// True when the brief ticked it off rather than the owner. Only such a task may be
    /// reopened if the shop shows it is needed again.
    /// </summary>
    [BsonElement("auto_finished")]
    public bool AutoFinished { get; set; }

    /// <summary>What showed the brief that one of the owner's own tasks was done.</summary>
    [BsonElement("done_note")]
    [BsonIgnoreIfNull]
    public string? DoneNote { get; set; }

    /// <summary>The Gmail link of the email that showed it, if it was an email.</summary>
    [BsonElement("done_email")]
    [BsonIgnoreIfNull]
    public string? DoneEmail { get; set; }

    /// <summary>The owner reopened it after the brief ticked it off, so the brief leaves it alone.</summary>
    [BsonElement("keep_open")]
    public bool KeepOpen { get; set; }

    /// <summary>The sold guitar's shop listing, while its Reverb listing still has to be ended. Cleared once that is settled.</summary>
    [BsonElement("end_on_reverb")]
    [BsonIgnoreIfNull]
    public string? EndOnReverb { get; set; }

    /// <summary>How often ending it has failed.</summary>
    [BsonElement("reverb_tries")]
    [BsonIgnoreIfDefault]
    public int ReverbTries { get; set; }

    /// <summary>An automatic task the owner deleted. Kept, hidden, so the next brief does not add it back.</summary>
    [BsonElement("dismissed")]
    public bool Dismissed { get; set; }

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("completed_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime? CompletedAt { get; set; }

    /// <summary>Shown first and marked on the board: until it is done, a sold guitar can be sold again.</summary>
    [BsonIgnore]
    public bool Urgent => Services.RemovalTaskRules.IsRemoval(Key);
}

public static class OwnerTaskStatus
{
    public const string Todo = "todo";
    public const string Doing = "doing";
    public const string Done = "done";

    public static bool IsValid(string? status) => status is Todo or Doing or Done;
}

public static class OwnerTaskSource
{
    /// <summary>Written by the owner.</summary>
    public const string Owner = "owner";
    /// <summary>Worked out from shop records (an order to ship, an offer to answer).</summary>
    public const string Shop = "shop";
    /// <summary>Added by Claude while writing the brief (say, from an email).</summary>
    public const string Brief = "brief";
}

/// <summary>
/// A guitar the shop bought: read from Reverb's API, or found by the brief in an email from
/// another shop. Kept until it is listed, so its tasks do not depend on how far back
/// Reverb's list goes.
/// </summary>
public class ShopPurchase
{
    /// <summary>"reverb:27102718". Also the start of its tasks' keys.</summary>
    [BsonId]
    public string Key { get; set; } = string.Empty;

    /// <summary>Where it was bought, spelled the way the books spell it ("Reverb").</summary>
    [BsonElement("source")]
    public string Source { get; set; } = string.Empty;

    [BsonElement("reference")]
    public string Reference { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("bought_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime BoughtAt { get; set; }

    /// <summary>Everything paid for it, in dollars. Null when not known.</summary>
    [BsonElement("total")]
    public decimal? Total { get; set; }

    [BsonElement("carrier")]
    public string? Carrier { get; set; }

    [BsonElement("tracking")]
    public string? Tracking { get; set; }

    [BsonElement("arrived")]
    public bool Arrived { get; set; }

    [BsonElement("cancelled")]
    public bool Cancelled { get; set; }

    /// <summary>The shop listing it became. Set once.</summary>
    [BsonElement("listing_id")]
    public string? ListingId { get; set; }
}

/// <summary>
/// A sale on a marketplace the site cannot ask, read by the brief in an email. Kept, so the same
/// email read again does nothing, even if the guitar has come back since.
/// </summary>
public class ShopSale
{
    /// <summary>"gear-exchange:471117".</summary>
    [BsonId]
    public string Key { get; set; } = string.Empty;

    /// <summary>Spelled as in Finances ("Gear Exchange").</summary>
    [BsonElement("source")]
    public string Source { get; set; } = string.Empty;

    [BsonElement("reference")]
    public string Reference { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("sold_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime SoldAt { get; set; }

    [BsonElement("price")]
    public decimal? Price { get; set; }

    /// <summary>The Gmail link of the email.</summary>
    [BsonElement("email")]
    public string Email { get; set; } = string.Empty;

    /// <summary>One of <see cref="ShopSaleResult"/>.</summary>
    [BsonElement("result")]
    public string Result { get; set; } = string.Empty;

    /// <summary>The guitar that sold, when that is clear.</summary>
    [BsonElement("listing_id")]
    public string? ListingId { get; set; }
}

public static class ShopSaleResult
{
    /// <summary>The guitar was marked sold and taken off the site.</summary>
    public const string Marked = "marked";
    /// <summary>The owner had already taken it down. Its finance row is still marked sold, unless the owner did that too.</summary>
    public const string ByHand = "by_hand";
    /// <summary>No single guitar on the site fits. The owner has a task to sort it out.</summary>
    public const string Unclear = "unclear";
}

/// <summary>One day's brief, as Claude wrote it.</summary>
public class DailyBrief
{
    /// <summary>The shop day, "yyyy-MM-dd". A second run that day replaces the first.</summary>
    [BsonId]
    public string Day { get; set; } = string.Empty;

    [BsonElement("headline")]
    public string Headline { get; set; } = string.Empty;

    [BsonElement("sections")]
    public List<BriefSection> Sections { get; set; } = new();

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class BriefSection
{
    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("items")]
    public List<string> Items { get; set; } = new();

    /// <summary>The Gmail link behind each item, in the same order; null for one that came from no email.</summary>
    [BsonElement("emails")]
    public List<string?> Emails { get; set; } = new();
}
