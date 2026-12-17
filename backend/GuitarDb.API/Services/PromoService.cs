using System.Globalization;
using GuitarDb.API.Models;

namespace GuitarDb.API.Services;

/// <summary>
/// The seasonal offer for new customers: the popup, the reminder bar, the code in the
/// signup email and the code at checkout all follow this one answer, so they start and
/// stop together. The code is an ordinary row in discount_codes; switching it off there
/// (PATCH api/admin/discount-codes/{id}/active) ends the whole promo early.
/// </summary>
public class PromoService
{
    private readonly MongoDbService _mongoDbService;
    private readonly ILogger<PromoService> _logger;

    public PromoService(MongoDbService mongoDbService, ILogger<PromoService> logger)
    {
        _mongoDbService = mongoDbService;
        _logger = logger;
    }

    /// <summary>Christmas 2026: 20% off a first guitar, up to $100, through January 1 Eastern.</summary>
    public static DiscountCode Christmas() => new()
    {
        Code = "XMAS20",
        PercentOff = 20m,
        MaxAmountOff = 100m,
        NewCustomersOnly = true,
        MaxUsesPerUser = 1,
        StartsAt = new DateTime(2026, 12, 17, 5, 0, 0, DateTimeKind.Utc),
        // Midnight Eastern as January 1 ends.
        ExpiresAt = new DateTime(2027, 1, 2, 5, 0, 0, DateTimeKind.Utc),
        Source = DiscountCodeSource.Promo
    };

    public static bool IsRunning(DiscountCode? code, DateTime utcNow) =>
        code is { Active: true } && utcNow >= code.StartsAt && utcNow < code.ExpiresAt;

    /// <summary>The offer in a sentence: "20% off your first guitar, up to $100."</summary>
    public static string Describe(DiscountCode code)
    {
        var cap = code.MaxAmountOff.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $", up to ${code.MaxAmountOff.Value:0.##}")
            : "";
        return string.Create(CultureInfo.InvariantCulture, $"{code.PercentOff:0.##}% off your first guitar{cap}.");
    }

    /// <summary>The last shop-local day the code works.</summary>
    public static DateTime LastDay(DiscountCode code) => ShopCalendar.DayOf(code.ExpiresAt.AddSeconds(-1));

    /// <summary>The promo code when the offer is running, else null. Never throws.</summary>
    public async Task<DiscountCode?> GetRunningAsync()
    {
        try
        {
            var now = DateTime.UtcNow;
            var promo = Christmas();
            if (!IsRunning(promo, now)) return null;

            var saved = await _mongoDbService.GetDiscountCodeAsync(promo.Code);
            if (saved == null)
            {
                // First visit since the promo opened. Two at once is fine: the code is unique.
                await _mongoDbService.TryCreateDiscountCodeAsync(promo);
                saved = await _mongoDbService.GetDiscountCodeAsync(promo.Code);
            }

            return IsRunning(saved, now) ? saved : null;
        }
        catch (Exception ex)
        {
            // An offer is never worth failing a signup or a page over.
            _logger.LogWarning(ex, "Could not look up the current promo");
            return null;
        }
    }

    /// <summary>The promo code if this account could use it right now, else null. Never throws.</summary>
    public async Task<DiscountCode?> GetUsableCodeAsync(string userId)
    {
        var code = await GetRunningAsync();
        if (code == null) return null;

        try
        {
            var uses = await _mongoDbService.CountDiscountRedemptionsByUserAsync(code.Code, userId);
            var isNew = !await _mongoDbService.HasBoughtGuitarAsync(userId);
            return DiscountRules.Evaluate(code, DateTime.UtcNow, userId, uses, isNew).Valid ? code : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not check the promo for user {UserId}", userId);
            return null;
        }
    }
}
