using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

/// <summary>
/// Turns the address a buyer typed at checkout into what Printful accepts. Printful wants
/// a two-letter country code, and for the US, Canada and Australia a state code too,
/// while the site's address form takes the state as free text ("Ohio", "ohio", "OH").
/// </summary>
public static class PrintfulAddress
{
    /// <summary>Countries where Printful refuses an order without a state code.</summary>
    private static readonly HashSet<string> StateRequired = new(StringComparer.OrdinalIgnoreCase) { "US", "CA", "AU" };

    public static bool RequiresState(string countryCode) => StateRequired.Contains(countryCode);

    /// <summary>Two-letter country code for a country name or code, or null when it is neither.</summary>
    public static string? CountryCode(string? country) =>
        CountryCodes.TryResolve(country, out var code) ? code : null;

    /// <summary>
    /// The state or province code for a typed state. Null when the country needs one and
    /// the text is not a state we know; for any other country the text is passed through.
    /// </summary>
    public static string? StateCode(string countryCode, string? state)
    {
        var value = (state ?? "").Trim().TrimEnd('.');
        if (value.Length == 0) return RequiresState(countryCode) ? null : "";

        var table = countryCode.ToUpperInvariant() switch
        {
            "US" => UsStates,
            "CA" => CanadianProvinces,
            "AU" => AustralianStates,
            _ => null
        };
        if (table == null) return value;

        if (table.TryGetValue(value, out var code)) return code;

        var upper = value.ToUpperInvariant();
        return table.Values.Contains(upper) ? upper : null;
    }

    /// <summary>
    /// The address as Printful's "recipient", or a sentence saying what is wrong with it
    /// that can be shown to the buyer.
    /// </summary>
    public static (PrintfulRecipient? Recipient, string? Error) ToRecipient(OrderShippingAddress address, string? email)
    {
        var country = CountryCode(address.Country);
        if (country == null)
        {
            return (null, "We couldn't read the country on your shipping address. Please edit the address and pick a country.");
        }

        var state = StateCode(country, address.State);
        if (state == null)
        {
            return (null, "We couldn't read the state or province on your shipping address. Please edit the address and enter it in full (for example \"Ohio\") or as its two-letter code.");
        }

        return (new PrintfulRecipient
        {
            Name = address.FullName.Trim(),
            Address1 = address.Line1.Trim(),
            Address2 = string.IsNullOrWhiteSpace(address.Line2) ? null : address.Line2.Trim(),
            City = address.City.Trim(),
            StateCode = state.Length == 0 ? null : state,
            CountryCode = country,
            Zip = address.PostalCode.Trim(),
            Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim()
        }, null);
    }

    private static readonly Dictionary<string, string> UsStates = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Alabama", "AL" }, { "Alaska", "AK" }, { "Arizona", "AZ" }, { "Arkansas", "AR" },
        { "California", "CA" }, { "Colorado", "CO" }, { "Connecticut", "CT" }, { "Delaware", "DE" },
        { "District of Columbia", "DC" }, { "Washington DC", "DC" }, { "Washington D.C", "DC" },
        { "Florida", "FL" }, { "Georgia", "GA" }, { "Hawaii", "HI" }, { "Idaho", "ID" },
        { "Illinois", "IL" }, { "Indiana", "IN" }, { "Iowa", "IA" }, { "Kansas", "KS" },
        { "Kentucky", "KY" }, { "Louisiana", "LA" }, { "Maine", "ME" }, { "Maryland", "MD" },
        { "Massachusetts", "MA" }, { "Michigan", "MI" }, { "Minnesota", "MN" }, { "Mississippi", "MS" },
        { "Missouri", "MO" }, { "Montana", "MT" }, { "Nebraska", "NE" }, { "Nevada", "NV" },
        { "New Hampshire", "NH" }, { "New Jersey", "NJ" }, { "New Mexico", "NM" }, { "New York", "NY" },
        { "North Carolina", "NC" }, { "North Dakota", "ND" }, { "Ohio", "OH" }, { "Oklahoma", "OK" },
        { "Oregon", "OR" }, { "Pennsylvania", "PA" }, { "Rhode Island", "RI" }, { "South Carolina", "SC" },
        { "South Dakota", "SD" }, { "Tennessee", "TN" }, { "Texas", "TX" }, { "Utah", "UT" },
        { "Vermont", "VT" }, { "Virginia", "VA" }, { "Washington", "WA" }, { "West Virginia", "WV" },
        { "Wisconsin", "WI" }, { "Wyoming", "WY" },
        { "Puerto Rico", "PR" }, { "Guam", "GU" }, { "US Virgin Islands", "VI" },
        { "American Samoa", "AS" }, { "Northern Mariana Islands", "MP" },
        { "Armed Forces Americas", "AA" }, { "Armed Forces Europe", "AE" }, { "Armed Forces Pacific", "AP" }
    };

    private static readonly Dictionary<string, string> CanadianProvinces = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Alberta", "AB" }, { "British Columbia", "BC" }, { "Manitoba", "MB" }, { "New Brunswick", "NB" },
        { "Newfoundland and Labrador", "NL" }, { "Newfoundland", "NL" }, { "Northwest Territories", "NT" },
        { "Nova Scotia", "NS" }, { "Nunavut", "NU" }, { "Ontario", "ON" }, { "Prince Edward Island", "PE" },
        { "Quebec", "QC" }, { "Québec", "QC" }, { "Saskatchewan", "SK" }, { "Yukon", "YT" }
    };

    private static readonly Dictionary<string, string> AustralianStates = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Australian Capital Territory", "ACT" }, { "New South Wales", "NSW" }, { "Northern Territory", "NT" },
        { "Queensland", "QLD" }, { "South Australia", "SA" }, { "Tasmania", "TAS" }, { "Victoria", "VIC" },
        { "Western Australia", "WA" }
    };
}
