using System.Text.RegularExpressions;
using GuitarDb.API.Attributes;
using GuitarDb.API.DTOs;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;

namespace GuitarDb.API.Controllers;

/// <summary>
/// The admin lookup tool: search Reverb's catalog for any guitar, price it from the same sold
/// median as the deal finders, and keep what it was bought for and what to list it at.
/// </summary>
[ApiController]
[Route("api/admin/guitar-lookup")]
[AdminAuthorize]
public class AdminGuitarLookupController : ControllerBase
{
    private const int MaxQueryLength = 120;
    private const string ProductNotLoaded = "Couldn't load this guitar's sold prices from Reverb. Try again in a minute.";

    private readonly SoldPriceService _soldPrices;
    private readonly MongoDbService _db;

    public AdminGuitarLookupController(SoldPriceService soldPrices, MongoDbService db)
    {
        _soldPrices = soldPrices;
        _db = db;
    }

    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery] string? q, CancellationToken ct = default)
    {
        var text = q?.Trim() ?? "";
        if (text.Length < 2) return BadRequest(new { error = "Type a brand or model to look up" });
        if (text.Length > MaxQueryLength) return BadRequest(new { error = "That search is too long" });

        var (guitars, failed) = await _soldPrices.SearchGuitarsAsync(text, ct);
        if (failed) return StatusCode(502, new { error = "Couldn't reach Reverb. Try again in a minute." });
        return Ok(guitars.Select(GuitarLookupResultDto.From));
    }

    /// <summary>
    /// One product's sold price, in the trade-in panel's shape. The admin picked the product
    /// by name, so it is judged like a manual match: only few or out-of-date sales count against it.
    /// </summary>
    [HttpGet("products/{productId}")]
    public async Task<IActionResult> GetProduct(string productId, CancellationToken ct = default)
    {
        if (!IsProductId(productId)) return BadRequest(new { error = "Invalid product ID" });

        var (product, stale, _) = await _soldPrices.GetProductAsync(productId, ct);
        if (product == null) return StatusCode(502, new { error = ProductNotLoaded });

        var result = new SoldPriceResult { Product = product, MatchSource = MatchSources.Manual, Stale = stale };
        return Ok(TradeInSoldPriceDto.From(result, null, null));
    }

    [HttpGet("saved")]
    public async Task<IActionResult> GetSaved(CancellationToken ct = default)
    {
        var guitars = await _db.GetSavedGuitarsAsync(ct);
        var medians = await _db.GetProductMediansAsync(guitars.Select(g => g.ProductId), ct);
        return Ok(guitars.Select(g => SavedGuitarDto.From(g, medians.GetValueOrDefault(g.ProductId))));
    }

    [HttpPost("saved")]
    public async Task<IActionResult> Save([FromBody] SaveGuitarRequest request, CancellationToken ct = default)
    {
        if (!IsProductId(request.ProductId)) return BadRequest(new { error = "Invalid product ID" });

        var (product, _, _) = await _soldPrices.GetProductAsync(request.ProductId, ct);
        if (product == null) return StatusCode(502, new { error = ProductNotLoaded });

        var guitar = new SavedGuitar
        {
            ProductId = product.ProductId,
            Title = product.Title.Trim(),
            ImageUrl = request.ImageUrl?.StartsWith("https://") == true ? request.ImageUrl : null,
            BoughtFor = request.BoughtFor,
            ListAt = request.ListAt,
        };
        await _db.CreateSavedGuitarAsync(guitar, ct);
        return Ok(SavedGuitarDto.From(guitar, product.Median));
    }

    [HttpPut("saved/{id}")]
    public async Task<IActionResult> UpdateSaved(string id, [FromBody] SavedGuitarPrices prices, CancellationToken ct = default)
    {
        var guitar = ObjectId.TryParse(id, out _)
            ? await _db.UpdateSavedGuitarAsync(id, prices.BoughtFor, prices.ListAt, ct)
            : null;
        if (guitar == null) return NotFound(new { error = "That saved guitar no longer exists" });

        var medians = await _db.GetProductMediansAsync(new[] { guitar.ProductId }, ct);
        return Ok(SavedGuitarDto.From(guitar, medians.GetValueOrDefault(guitar.ProductId)));
    }

    [HttpDelete("saved/{id}")]
    public async Task<IActionResult> DeleteSaved(string id, CancellationToken ct = default)
    {
        if (!ObjectId.TryParse(id, out _) || !await _db.DeleteSavedGuitarAsync(id, ct))
            return NotFound(new { error = "That saved guitar no longer exists" });
        return Ok(new { success = true });
    }

    private static bool IsProductId(string? id) => id != null && Regex.IsMatch(id, @"^\d{1,18}$");
}
