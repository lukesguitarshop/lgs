using Microsoft.AspNetCore.Http;

namespace GuitarDb.API.DTOs;

// User-facing
public class SubmitTradeInRequest
{
    public string Brand { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Condition { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public List<IFormFile>? Photos { get; set; }
}

public class AcceptTradeInOfferRequest
{
    public string Type { get; set; } = string.Empty; // "cash" or "credit"
    public string? PaypalEmail { get; set; } // required when type == "cash"
}

public class TradeInRequestDto
{
    public string Id { get; set; } = string.Empty;
    public string Brand { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Condition { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public bool CanCancel { get; set; }
    public List<TradeInPhotoDto> Photos { get; set; } = new();
    public TradeInOfferDto? ActiveOffer { get; set; }
    public TradeInShippingDto? Shipping { get; set; }
    public TradeInPayoutDto? Payout { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class TradeInPhotoDto
{
    public string Url { get; set; } = string.Empty;
}

public class TradeInOfferDto
{
    public decimal CashOffer { get; set; }
    public decimal StoreCreditOffer { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string? AcceptedType { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? DeclinedAt { get; set; }
    public bool IsExpired { get; set; }
}

public class TradeInAddressDto
{
    public string FullName { get; set; } = string.Empty;
    public string Line1 { get; set; } = string.Empty;
    public string? Line2 { get; set; }
    public string City { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string PostalCode { get; set; } = string.Empty;
    public string Country { get; set; } = string.Empty;

    public static TradeInAddressDto? From(GuitarDb.API.Models.UserShippingAddress? a) => a == null ? null : new TradeInAddressDto
    {
        FullName = a.FullName, Line1 = a.Line1, Line2 = a.Line2, City = a.City,
        State = a.State, PostalCode = a.PostalCode, Country = a.Country
    };
}

public class TradeInShippingDto
{
    public TradeInAddressDto? ReturnAddress { get; set; }
    public bool CanEditReturnAddress { get; set; }
    public string? LabelUrl { get; set; }
    /// <summary>True when the guitar ships in from outside the US.</summary>
    public bool NeedsCustomsForms { get; set; }
    public string? CustomsUrl { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public DateTime? InspectedAt { get; set; }
}

public class TradeInPayoutDto
{
    public DateTime? CompletedAt { get; set; }
    public DateTime? PaidAt { get; set; }
}

// Admin
public class AdminTradeInListItemDto
{
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string Brand { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Condition { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int PhotoCount { get; set; }
    public string? ThumbnailUrl { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AdminTradeInDetailDto : TradeInRequestDto
{
    public bool CanOffer { get; set; }
    public string Email { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public List<TradeInOfferDto> AllOffers { get; set; } = new();
    public string? PaypalEmail { get; set; }
    public string? PaypalTransactionId { get; set; }
    public string? InspectionNotes { get; set; }
}

public class CreateTradeInOfferRequest
{
    public decimal CashOffer { get; set; }
    public decimal StoreCreditOffer { get; set; }
    public int ExpirationDays { get; set; } = 7;
}

public class MarkInspectedRequest
{
    public string? Notes { get; set; }
}

public class MarkPaidRequest
{
    public string? PaypalTransactionId { get; set; }
}

public class AdminEditTradeInRequest
{
    public string? Brand { get; set; }
    public string? Model { get; set; }
    public string? Condition { get; set; }
    public string? Notes { get; set; }
}

public class RejectTradeInRequest
{
    public string? Reason { get; set; }
}

/// <summary>
/// What a trade-in's guitar sells for on Reverb, in the shape the deal finders' sold-price
/// fields use so the admin page can show the same sold-history panel.
/// </summary>
public class TradeInSoldPriceDto
{
    public string? ProductId { get; set; }
    public string? ProductTitle { get; set; }
    public string? ProductUrl { get; set; }
    public decimal? SoldMedian { get; set; }
    public int? SoldSaleCount { get; set; }
    public int? SoldWindowMonths { get; set; }
    public string? MatchSource { get; set; }
    public bool PriceReliable { get; set; }
    public string? UnreliableReason { get; set; }
    public decimal? PriceGuideLow { get; set; }
    public decimal? PriceGuideHigh { get; set; }
    public string? DetectedYear { get; set; }
    public string? YearSource { get; set; }

    /// <summary>Reverb couldn't be reached, so "no match" may just mean "try again".</summary>
    public bool LookupError { get; set; }

    public static TradeInSoldPriceDto From(GuitarDb.API.Services.SoldPriceResult result, string? detectedYear, string? yearSource)
    {
        var dto = new TradeInSoldPriceDto
        {
            DetectedYear = detectedYear,
            YearSource = yearSource,
            LookupError = result.LookupError,
        };

        var product = result.Product;
        if (product == null) return dto;

        dto.ProductId = product.ProductId;
        dto.ProductTitle = product.Title;
        dto.ProductUrl = product.WebUrl;
        dto.SoldMedian = product.Median;
        dto.SoldSaleCount = product.SaleCount;
        dto.SoldWindowMonths = product.WindowMonths;
        dto.MatchSource = result.MatchSource;
        dto.PriceGuideLow = product.UsedLowPrice;
        dto.PriceGuideHigh = product.NewLowPrice;
        dto.UnreliableReason = GuitarDb.API.Services.SoldPriceService.UnreliableReasonFor(result);
        dto.PriceReliable = dto.UnreliableReason == null;
        return dto;
    }
}

// Store credit
public class StoreCreditDto
{
    public decimal Balance { get; set; }
    public List<StoreCreditEntryDto> History { get; set; } = new();
}

public class StoreCreditEntryDto
{
    public string Type { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
