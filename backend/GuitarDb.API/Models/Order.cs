using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace GuitarDb.API.Models;

public class Order
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("payment_method")]
    public string PaymentMethod { get; set; } = "stripe";

    [BsonElement("stripe_session_id")]
    [BsonIgnoreIfNull]
    public string? StripeSessionId { get; set; }

    [BsonElement("stripe_payment_intent_id")]
    [BsonIgnoreIfNull]
    public string? StripePaymentIntentId { get; set; }

    [BsonElement("paypal_order_id")]
    [BsonIgnoreIfNull]
    public string? PayPalOrderId { get; set; }

    [BsonElement("paypal_capture_id")]
    [BsonIgnoreIfNull]
    public string? PayPalCaptureId { get; set; }

    [BsonElement("items")]
    public List<OrderItem> Items { get; set; } = new();

    [BsonElement("shipping_address")]
    [BsonRequired]
    public OrderShippingAddress ShippingAddress { get; set; } = new();

    [BsonElement("total_amount")]
    public decimal TotalAmount { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = "USD";

    [BsonElement("status")]
    public string Status { get; set; } = "completed";

    [BsonElement("created_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("user_id")]
    [BsonRepresentation(BsonType.ObjectId)]
    [BsonIgnoreIfNull]
    public string? UserId { get; set; }

    [BsonElement("guest_session_id")]
    [BsonIgnoreIfNull]
    public string? GuestSessionId { get; set; }

    /// <summary>
    /// Where the buyer came from ("tiktok"): their latest tagged arrival before the
    /// order, else where they came from when they created their account. Null when unknown.
    /// </summary>
    [BsonElement("traffic_source")]
    [BsonIgnoreIfNull]
    public string? TrafficSource { get; set; }

    [BsonElement("guest_email")]
    [BsonIgnoreIfNull]
    public string? GuestEmail { get; set; }

    [BsonElement("tracking_carrier")]
    [BsonIgnoreIfNull]
    public string? TrackingCarrier { get; set; }

    [BsonElement("tracking_number")]
    [BsonIgnoreIfNull]
    public string? TrackingNumber { get; set; }

    /// <summary>
    /// When tracking first landed on the order. Stamped once, so editing a tracking
    /// number later does not reset it. Null on orders that predate the field.
    /// </summary>
    [BsonElement("shipped_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? ShippedAt { get; set; }

    /// <summary>
    /// When the package actually arrived — UPS's own delivery timestamp when the
    /// tracking poller supplied one, otherwise when it was marked delivered by hand.
    /// </summary>
    [BsonElement("delivered_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? DeliveredAt { get; set; }

    [BsonElement("store_credit_applied")]
    [BsonIgnoreIfDefault]
    public decimal StoreCreditApplied { get; set; } = 0;

    [BsonElement("store_credit_id")]
    [BsonRepresentation(BsonType.ObjectId)]
    [BsonIgnoreIfNull]
    public string? StoreCreditId { get; set; }

    /// <summary>The discount code used on this order, normalized. Null when none was.</summary>
    [BsonElement("discount_code")]
    [BsonIgnoreIfNull]
    public string? DiscountCode { get; set; }

    /// <summary>What the code took off, in the order's currency.</summary>
    [BsonElement("discount_amount")]
    [BsonIgnoreIfDefault]
    public decimal DiscountAmount { get; set; } = 0m;

    /// <summary>
    /// "sale" for a normal purchase, "deposit" for a reservation deposit payment.
    /// Deposit orders are partial payments, not sales — they must be distinguishable
    /// in the Orders tab and in reporting.
    /// </summary>
    [BsonElement("order_type")]
    public string OrderType { get; set; } = Models.OrderType.Sale;

    /// <summary>Deposit already paid and credited against this order's total.</summary>
    [BsonElement("deposit_applied")]
    [BsonIgnoreIfDefault]
    public decimal DepositApplied { get; set; } = 0m;

    /// <summary>The deposit order(s) whose payments were credited here.</summary>
    [BsonElement("deposit_order_ids")]
    [BsonIgnoreIfNull]
    public List<string>? DepositOrderIds { get; set; }

    /// <summary>Reservations this order settles (or, for a deposit order, pays into).</summary>
    [BsonElement("reservation_ids")]
    [BsonIgnoreIfNull]
    public List<string>? ReservationIds { get; set; }

    /// <summary>
    /// Where the sale happened: "web" for a shopper checking out on the site, "in_person"
    /// for a sale the admin rang up from the In-Person Sale tool. Orders written before
    /// the field existed deserialize as "web".
    /// </summary>
    [BsonElement("source")]
    public string Source { get; set; } = OrderSource.Web;

    /// <summary>
    /// "ship" when the guitar goes out by carrier, "handed_over" when the buyer walked out
    /// with it. Handed-over orders carry no address and no tracking, and are written as
    /// delivered from the start.
    /// </summary>
    [BsonElement("fulfillment")]
    public string Fulfillment { get; set; } = OrderFulfillment.Ship;

    /// <summary>
    /// The buyer's name on an order that has no account behind it. Filled from Stripe's
    /// customer details when it captured one, otherwise typed in by the admin later.
    /// Account-backed orders leave this null and read the name from the user.
    /// </summary>
    [BsonElement("buyer_name")]
    [BsonIgnoreIfNull]
    public string? BuyerName { get; set; }

    [BsonElement("buyer_phone")]
    [BsonIgnoreIfNull]
    public string? BuyerPhone { get; set; }

    /// <summary>Free text for the admin: how the buyer was met, what was agreed, and so on.</summary>
    [BsonElement("admin_notes")]
    [BsonIgnoreIfNull]
    public string? AdminNotes { get; set; }

    /// <summary>
    /// True until the admin has confirmed the buyer's details on an account-less order.
    /// Set on every in-person sale so the Orders tab keeps asking until it is done.
    /// </summary>
    [BsonElement("needs_details")]
    [BsonIgnoreIfDefault]
    public bool NeedsDetails { get; set; }

    /// <summary>The admin who ran an in-person sale.</summary>
    [BsonElement("created_by_admin_id")]
    [BsonRepresentation(BsonType.ObjectId)]
    [BsonIgnoreIfNull]
    public string? CreatedByAdminId { get; set; }

    /// <summary>
    /// Shipping the buyer paid, already included in TotalAmount. Only merch orders charge
    /// any; guitars ship free.
    /// </summary>
    [BsonElement("shipping_amount")]
    [BsonIgnoreIfDefault]
    public decimal ShippingAmount { get; set; } = 0m;

    /// <summary>Where a merch order stands with Printful. Null on every other order.</summary>
    [BsonElement("printful")]
    [BsonIgnoreIfNull]
    public PrintfulFulfillment? Printful { get; set; }
}

/// <summary>The Printful side of a merch order: whether it was handed over, and how it is going.</summary>
[BsonIgnoreExtraElements]
public class PrintfulFulfillment
{
    /// <summary>One of <see cref="PrintfulStatus"/>, or Printful's own status once it has the order.</summary>
    [BsonElement("status")]
    public string Status { get; set; } = PrintfulStatus.NotSubmitted;

    /// <summary>Printful's id for the order, once it has accepted it.</summary>
    [BsonElement("order_id")]
    [BsonIgnoreIfNull]
    public long? OrderId { get; set; }

    /// <summary>The Printful shipping method the buyer was quoted ("STANDARD").</summary>
    [BsonElement("shipping_method")]
    public string ShippingMethod { get; set; } = "STANDARD";

    /// <summary>What Printful charges the shop for this order: printing, shipping and tax.</summary>
    [BsonElement("cost")]
    [BsonIgnoreIfNull]
    public decimal? Cost { get; set; }

    /// <summary>Why the hand-over failed, in Printful's words, when it did.</summary>
    [BsonElement("error")]
    [BsonIgnoreIfNull]
    public string? Error { get; set; }

    [BsonElement("tracking_url")]
    [BsonIgnoreIfNull]
    public string? TrackingUrl { get; set; }

    [BsonElement("submitted_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    [BsonIgnoreIfNull]
    public DateTime? SubmittedAt { get; set; }

    [BsonElement("updated_at")]
    [BsonDateTimeOptions(Kind = DateTimeKind.Utc)]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class PrintfulStatus
{
    /// <summary>Paid for on the site, not yet sent to Printful.</summary>
    public const string NotSubmitted = "not_submitted";
    /// <summary>A hand-over is in flight; stops two of them running at once.</summary>
    public const string Submitting = "submitting";
    /// <summary>Printful refused the order or could not be reached. Needs a retry from the admin.</summary>
    public const string SubmitFailed = "submit_failed";

    // Printful's own statuses, stored as it reports them.
    public const string Draft = "draft";
    public const string Pending = "pending";
    public const string InProcess = "inprocess";
    public const string OnHold = "onhold";
    public const string Partial = "partial";
    public const string Fulfilled = "fulfilled";
    public const string Failed = "failed";
    public const string Canceled = "canceled";

    /// <summary>Printful has the order and is still working on it, so it is worth asking again.</summary>
    public static bool IsOpen(string? status) =>
        status is Draft or Pending or InProcess or OnHold or Partial;

    /// <summary>The order never reached Printful and can be sent (again).</summary>
    public static bool CanSubmit(string? status) => status is NotSubmitted or SubmitFailed;
}

public static class OrderType
{
    public const string Sale = "sale";
    public const string Deposit = "deposit";
    /// <summary>Print-on-demand merch, made and shipped by Printful.</summary>
    public const string Merch = "merch";
}

public static class OrderSource
{
    public const string Web = "web";
    public const string InPerson = "in_person";
}

public static class OrderFulfillment
{
    public const string Ship = "ship";
    public const string HandedOver = "handed_over";

    public static bool IsValid(string? value) => value == Ship || value == HandedOver;
}

public class OrderItem
{
    [BsonElement("listing_id")]
    public string ListingId { get; set; } = string.Empty;

    [BsonElement("listing_title")]
    public string ListingTitle { get; set; } = string.Empty;

    [BsonElement("price")]
    public decimal Price { get; set; }

    [BsonElement("currency")]
    public string Currency { get; set; } = "USD";

    [BsonElement("quantity")]
    public int Quantity { get; set; } = 1;

    /// <summary>Merch lines only: the Printful variant to print. ListingId holds the merch product id.</summary>
    [BsonElement("printful_sync_variant_id")]
    [BsonIgnoreIfNull]
    public long? PrintfulSyncVariantId { get; set; }

    [BsonElement("image_url")]
    [BsonIgnoreIfNull]
    public string? ImageUrl { get; set; }
}

public class OrderShippingAddress
{
    [BsonElement("full_name")]
    public string FullName { get; set; } = string.Empty;

    [BsonElement("line1")]
    public string Line1 { get; set; } = string.Empty;

    [BsonElement("line2")]
    public string? Line2 { get; set; }

    [BsonElement("city")]
    public string City { get; set; } = string.Empty;

    [BsonElement("state")]
    public string State { get; set; } = string.Empty;

    [BsonElement("postal_code")]
    public string PostalCode { get; set; } = string.Empty;

    [BsonElement("country")]
    public string Country { get; set; } = string.Empty;
}
