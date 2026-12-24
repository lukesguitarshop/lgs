using System.Text.Json;
using System.Text.Json.Serialization;

namespace GuitarDb.API.Models.Reverb;

/// <summary>A page of the shop's own sales, from /my/orders/selling/*.</summary>
public class ReverbOrdersResponse
{
    [JsonPropertyName("total")]
    public int Total { get; set; }

    [JsonPropertyName("current_page")]
    public int CurrentPage { get; set; } = 1;

    [JsonPropertyName("total_pages")]
    public int TotalPages { get; set; } = 1;

    [JsonPropertyName("orders")]
    public List<ReverbOrder>? Orders { get; set; }
}

public class ReverbOrder
{
    [JsonPropertyName("order_number")]
    [JsonConverter(typeof(StringOrNumberConverter))]
    public string OrderNumber { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("quantity")]
    public int? Quantity { get; set; }

    [JsonPropertyName("buyer_name")]
    public string? BuyerName { get; set; }

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAt { get; set; }

    [JsonPropertyName("paid_at")]
    public DateTimeOffset? PaidAt { get; set; }

    /// <summary>What the buyer paid, shipping and tax included.</summary>
    [JsonPropertyName("total")]
    public ReverbMoney? Total { get; set; }

    [JsonPropertyName("amount_product")]
    public ReverbMoney? AmountProduct { get; set; }

    /// <summary>What reaches the shop once Reverb has taken its fees.</summary>
    [JsonPropertyName("direct_checkout_payout")]
    public ReverbMoney? Payout { get; set; }

    [JsonPropertyName("local_pickup")]
    public bool? LocalPickup { get; set; }

    [JsonPropertyName("shipping_provider")]
    public string? ShippingProvider { get; set; }

    [JsonPropertyName("shipping_code")]
    public string? ShippingCode { get; set; }

    [JsonPropertyName("shipping_address")]
    public ReverbOrderAddress? ShippingAddress { get; set; }

    [JsonPropertyName("_links")]
    public ReverbOrderLinks? Links { get; set; }
}

public class ReverbMoney
{
    [JsonPropertyName("amount_cents")]
    public long? AmountCents { get; set; }

    [JsonPropertyName("currency")]
    public string? Currency { get; set; }

    [JsonIgnore]
    public decimal? Value => AmountCents / 100m;
}

public class ReverbOrderAddress
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("street_address")]
    public string? StreetAddress { get; set; }

    [JsonPropertyName("extended_address")]
    public string? ExtendedAddress { get; set; }

    [JsonPropertyName("locality")]
    public string? Locality { get; set; }

    [JsonPropertyName("region")]
    public string? Region { get; set; }

    [JsonPropertyName("postal_code")]
    public string? PostalCode { get; set; }

    [JsonPropertyName("country_code")]
    public string? CountryCode { get; set; }

    [JsonPropertyName("phone")]
    public string? Phone { get; set; }
}

public class ReverbOrderLinks
{
    [JsonPropertyName("listing")]
    public ReverbLink? Listing { get; set; }

    [JsonPropertyName("web_listing")]
    public ReverbLink? WebListing { get; set; }

    [JsonPropertyName("web")]
    public ReverbLink? Web { get; set; }
}

/// <summary>Order numbers are documented as strings; this also accepts a bare number.</summary>
public class StringOrNumberConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number
            ? reader.GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture)
            : reader.GetString() ?? string.Empty;

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
