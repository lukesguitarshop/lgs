using System.Security.Claims;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;

namespace GuitarDb.API.Controllers;

/// <summary>What the storefront needs to show the current offer, if there is one.</summary>
[ApiController]
[Route("api/promo")]
public class PromoController : ControllerBase
{
    private readonly PromoService _promoService;

    public PromoController(PromoService promoService)
    {
        _promoService = promoService;
    }

    /// <summary>
    /// The running offer. Signed out, that is the offer without its code (the code comes
    /// in the signup email). Signed in, the code too, but only while this account can
    /// still use it. 204 when there is nothing to show.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Get()
    {
        Response.Headers.CacheControl = "no-store";

        var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var promo = userId == null
            ? await _promoService.GetRunningAsync()
            : await _promoService.GetUsableCodeAsync(userId);
        if (promo == null) return NoContent();

        return Ok(new
        {
            code = userId == null ? null : promo.Code,
            percentOff = promo.PercentOff,
            maxAmountOff = promo.MaxAmountOff,
            lastDay = PromoService.LastDay(promo).ToString("yyyy-MM-dd")
        });
    }
}
