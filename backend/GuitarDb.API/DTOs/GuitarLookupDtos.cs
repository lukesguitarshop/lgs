using GuitarDb.API.Models;
using GuitarDb.API.Models.Reverb;

namespace GuitarDb.API.DTOs;

/// <summary>A Reverb catalog product in the lookup tool's search results.</summary>
public class GuitarLookupResultDto
{
    public string ProductId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }

    /// <summary>Cheapest used one for sale on Reverb now.</summary>
    public decimal? UsedLowPrice { get; set; }

    public static GuitarLookupResultDto From(CspResponse product) => new()
    {
        ProductId = product.Id.ToString(),
        Title = product.Title.Trim(),
        ImageUrl = product.Photos?.FirstOrDefault()?.Links?.Small?.Href,
        UsedLowPrice = product.UsedLowPrice?.Amount > 0 ? product.UsedLowPrice.Amount : null,
    };
}

public class SavedGuitarDto
{
    public string Id { get; set; } = string.Empty;
    public string ProductId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public decimal? BoughtFor { get; set; }
    public decimal? ListAt { get; set; }

    /// <summary>The sold median as last fetched from Reverb.</summary>
    public decimal? SoldMedian { get; set; }
    public DateTime CreatedAt { get; set; }

    public static SavedGuitarDto From(SavedGuitar guitar, decimal? soldMedian) => new()
    {
        Id = guitar.Id!,
        ProductId = guitar.ProductId,
        Title = guitar.Title,
        ImageUrl = guitar.ImageUrl,
        BoughtFor = guitar.BoughtFor,
        ListAt = guitar.ListAt,
        SoldMedian = soldMedian,
        CreatedAt = guitar.CreatedAt,
    };
}

public class SavedGuitarPrices
{
    private const double Max = 1_000_000;

    [System.ComponentModel.DataAnnotations.Range(0, Max)]
    public decimal? BoughtFor { get; set; }

    [System.ComponentModel.DataAnnotations.Range(0, Max)]
    public decimal? ListAt { get; set; }
}

public class SaveGuitarRequest : SavedGuitarPrices
{
    public string ProductId { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
}
