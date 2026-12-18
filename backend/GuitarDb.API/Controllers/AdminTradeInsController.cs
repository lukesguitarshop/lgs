using GuitarDb.API.Attributes;
using GuitarDb.API.DTOs;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace GuitarDb.API.Controllers;

[ApiController]
[Route("api/admin/trade-ins")]
[AdminAuthorize]
public class AdminTradeInsController : ControllerBase
{
    private readonly MongoDbService _mongoDbService;
    private readonly EmailService _emailService;
    private readonly ILogger<AdminTradeInsController> _logger;
    private readonly IFileStorageService _fileStorage;
    private readonly SoldPriceService _soldPriceService;

    public AdminTradeInsController(MongoDbService mongoDbService, EmailService emailService,
        ILogger<AdminTradeInsController> logger, IFileStorageService fileStorage, SoldPriceService soldPriceService)
    {
        _soldPriceService = soldPriceService;
        _mongoDbService = mongoDbService;
        _emailService = emailService;
        _logger = logger;
        _fileStorage = fileStorage;
    }

    private string? GetAdminId() => User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

    private IActionResult Refuse(string action, TradeInRequest req) =>
        BadRequest(new { error = $"Can't {action} a trade-in that is {TradeInRules.EffectiveStatus(req)}" });

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status)
    {
        var requests = await _mongoDbService.GetAllTradeInRequestsAsync(status);
        var names = (await _mongoDbService.GetUsersByIdsAsync(requests.Select(r => r.UserId)))
            .ToDictionary(u => u.Id!, u => u.FullName);
        return Ok(requests.Select(r => new AdminTradeInListItemDto
        {
            Id = r.Id!,
            Email = r.Email,
            UserId = r.UserId,
            FullName = names.GetValueOrDefault(r.UserId),
            Brand = r.Brand,
            Model = r.Model,
            Condition = r.Condition,
            Status = TradeInRules.EffectiveStatus(r),
            PhotoCount = r.Photos.Count,
            ThumbnailUrl = r.Photos.FirstOrDefault()?.Url,
            CreatedAt = r.CreatedAt
        }));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetDetail(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });

        var active = req.Offers.LastOrDefault();
        var customer = await _mongoDbService.GetUserByIdAsync(req.UserId);
        return Ok(new AdminTradeInDetailDto
        {
            Id = req.Id!,
            UserId = req.UserId,
            FullName = customer?.FullName,
            Email = req.Email,
            Brand = req.Brand,
            Model = req.Model,
            Condition = req.Condition,
            Notes = req.Notes,
            Status = TradeInRules.EffectiveStatus(req),
            CanCancel = TradeInRules.CanAdminCancel(req),
            CanOffer = TradeInRules.CanOffer(req),
            Photos = req.Photos.Select(p => new TradeInPhotoDto { Url = p.Url }).ToList(),
            ActiveOffer = active == null ? null : new TradeInOfferDto
            {
                CashOffer = active.CashOffer,
                StoreCreditOffer = active.StoreCreditOffer,
                ExpiresAt = active.ExpiresAt,
                AcceptedType = active.AcceptedType,
                AcceptedAt = active.AcceptedAt,
                DeclinedAt = active.DeclinedAt,
                IsExpired = active.AcceptedAt == null && active.DeclinedAt == null
                            && active.ExpiresAt < DateTime.UtcNow
            },
            AllOffers = req.Offers.Select(o => new TradeInOfferDto
            {
                CashOffer = o.CashOffer,
                StoreCreditOffer = o.StoreCreditOffer,
                ExpiresAt = o.ExpiresAt,
                AcceptedType = o.AcceptedType,
                AcceptedAt = o.AcceptedAt,
                DeclinedAt = o.DeclinedAt,
                IsExpired = o.AcceptedAt == null && o.DeclinedAt == null && o.ExpiresAt < DateTime.UtcNow
            }).ToList(),
            PaypalEmail = active?.PaypalEmail,
            Shipping = new TradeInShippingDto
            {
                ReturnAddress = TradeInAddressDto.From(req.Shipping.ReturnAddress),
                CanEditReturnAddress = TradeInRules.CanSetReturnAddress(req),
                LabelUrl = req.Shipping.LabelUrl,
                NeedsCustomsForms = TradeInRules.NeedsCustomsForms(req),
                CustomsUrl = req.Shipping.CustomsUrl,
                ReceivedAt = req.Shipping.ReceivedAt,
                InspectedAt = req.Shipping.InspectedAt
            },
            InspectionNotes = req.Shipping.InspectionNotes,
            Payout = new TradeInPayoutDto
            {
                CompletedAt = req.Payout.CompletedAt,
                PaidAt = req.Payout.PaidAt
            },
            PaypalTransactionId = req.Payout.PaypalTransactionId,
            CreatedAt = req.CreatedAt
        });
    }

    /// <summary>
    /// What this guitar sells for on Reverb: the matched product and its sold median, found the
    /// way the deal finders do it (a manual fix for this brand + model, a learned alias, then a
    /// scored text search). Looked up on request; products and their sales come from the shared cache.
    /// </summary>
    [HttpGet("{id}/sold-price")]
    public async Task<IActionResult> GetSoldPrice(string id, CancellationToken ct = default)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });

        var (years, yearSource) = FindYears(req);
        var result = await _soldPriceService.ResolveAsync(new SoldPriceQuery
        {
            Make = req.Brand,
            Model = req.Model,
            Title = Title(req),
            Description = req.Notes,
            Years = years,
        }, ct);

        return Ok(TradeInSoldPriceDto.From(result, years?.ToString(), yearSource));
    }

    /// <summary>
    /// Tie this trade-in's brand + model (and every later trade-in or listing typed the same way)
    /// to a pasted reverb.com/p/... product, or confirm the current match, then price it.
    /// </summary>
    [HttpPost("{id}/product")]
    public async Task<IActionResult> SetProduct(string id, [FromBody] AdminController.SetProductRequest request, CancellationToken ct = default)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });

        var result = await _soldPriceService.SetManualProductAsync(req.Brand, req.Model, request.Url, ct, request.ProductId);
        if (result == null) return BadRequest(new { error = "That isn't a Reverb product link - paste a reverb.com/p/... page" });
        if (result.Product == null) return StatusCode(422, new { error = "Couldn't find that product on Reverb - check the link" });

        var (years, yearSource) = FindYears(req);
        return Ok(TradeInSoldPriceDto.From(result, years?.ToString(), yearSource));
    }

    private static string Title(TradeInRequest req) => $"{req.Brand} {req.Model}".Trim();

    /// <summary>The year the customer typed in the model or notes; it decides between products split by year range.</summary>
    private static (YearSpan? Years, string? Source) FindYears(TradeInRequest req) =>
        ListingFacts.FindYears(req.Brand, req.Model, null, Title(req), req.Notes);

    [HttpPost("{id}/offer")]
    public async Task<IActionResult> CreateOffer(string id, [FromBody] CreateTradeInOfferRequest request)
    {
        var adminId = GetAdminId();
        if (adminId == null) return Unauthorized(new { error = "Invalid token" });
        if (request.CashOffer < 0 || request.StoreCreditOffer < 0)
            return BadRequest(new { error = "Offers must be non-negative" });
        if (request.ExpirationDays <= 0 || request.ExpirationDays > 30)
            return BadRequest(new { error = "ExpirationDays must be between 1 and 30" });

        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanOffer(req)) return Refuse("send an offer on", req);

        req.Offers.Add(new TradeInOffer
        {
            CashOffer = request.CashOffer,
            StoreCreditOffer = request.StoreCreditOffer,
            ExpiresAt = DateTime.UtcNow.AddDays(request.ExpirationDays),
            CreatedByAdminId = adminId
        });
        req.Status = TradeInStatus.Offered;
        await _mongoDbService.UpdateTradeInRequestAsync(req);

        _ = _emailService.SendTradeInOfferReadyAsync(req.Email, req.Id!, req.Brand, req.Model,
            request.CashOffer, request.StoreCreditOffer, req.Offers.Last().ExpiresAt);

        return Ok(new { id = req.Id });
    }

    [HttpPost("{id}/label")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10 * 1024 * 1024)]
    public async Task<IActionResult> UploadLabel(string id, IFormFile label)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanUploadLabel(req)) return Refuse("upload a label for", req);
        if (label == null || label.Length == 0) return BadRequest(new { error = "Label file required" });
        if (label.ContentType != "application/pdf") return BadRequest(new { error = "Label must be a PDF" });
        if (label.Length > 10 * 1024 * 1024) return BadRequest(new { error = "Label must be under 10MB" });

        // A fresh key per upload, so a replaced label never serves the old PDF from a cache.
        await _fileStorage.DeletePrefixAsync(LabelPrefix(req));
        var key = $"{LabelPrefix(req)}-{DateTime.UtcNow.Ticks}.pdf";
        using var labelStream = label.OpenReadStream();
        var labelUrl = await _fileStorage.UploadAsync(key, labelStream, label.ContentType);

        req.Shipping.LabelUrl = labelUrl;
        req.Shipping.LabelUploadedAt = DateTime.UtcNow;
        await _mongoDbService.UpdateTradeInRequestAsync(req);

        // Outside the US the email waits for the customs forms, so nobody ships without them.
        if (TradeInRules.ShippingPaperworkReady(req))
            _ = _emailService.SendTradeInLabelReadyAsync(req.Email, req.Id!, req.Brand, req.Model, req.Shipping.CustomsUrl != null);
        return Ok(new { labelUrl = req.Shipping.LabelUrl });
    }

    /// <summary>The customs forms that go on the box with the label, for a guitar shipping in from outside the US.</summary>
    [HttpPost("{id}/customs")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10 * 1024 * 1024)]
    public async Task<IActionResult> UploadCustoms(string id, IFormFile customs)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanUploadLabel(req)) return Refuse("upload customs forms for", req);
        if (customs == null || customs.Length == 0) return BadRequest(new { error = "Customs forms file required" });
        if (customs.ContentType != "application/pdf") return BadRequest(new { error = "Customs forms must be a PDF" });
        if (customs.Length > 10 * 1024 * 1024) return BadRequest(new { error = "Customs forms must be under 10MB" });

        await _fileStorage.DeletePrefixAsync(CustomsPrefix(req));
        var key = $"{CustomsPrefix(req)}-{DateTime.UtcNow.Ticks}.pdf";
        using var stream = customs.OpenReadStream();
        req.Shipping.CustomsUrl = await _fileStorage.UploadAsync(key, stream, customs.ContentType);
        req.Shipping.CustomsUploadedAt = DateTime.UtcNow;
        await _mongoDbService.UpdateTradeInRequestAsync(req);

        if (req.Shipping.LabelUrl != null)
            _ = _emailService.SendTradeInLabelReadyAsync(req.Email, req.Id!, req.Brand, req.Model, true);
        return Ok(new { customsUrl = req.Shipping.CustomsUrl });
    }

    private static string CustomsPrefix(TradeInRequest req) => $"trade-ins/{req.Id}/customs";

    [HttpDelete("{id}/customs")]
    public async Task<IActionResult> RemoveCustoms(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanUploadLabel(req)) return Refuse("remove the customs forms for", req);
        if (req.Shipping.CustomsUrl == null) return BadRequest(new { error = "No customs forms have been uploaded yet" });

        req.Shipping.CustomsUrl = null;
        req.Shipping.CustomsUploadedAt = null;
        await _mongoDbService.UpdateTradeInRequestAsync(req);
        await _fileStorage.DeletePrefixAsync(CustomsPrefix(req));
        return Ok(new { id = req.Id });
    }

    /// <summary>Covers both the old fixed "label.pdf" key and the per-upload "label-{ticks}.pdf" keys.</summary>
    private static string LabelPrefix(TradeInRequest req) => $"trade-ins/{req.Id}/label";

    /// <summary>Takes the label down so a corrected one can be uploaded. Only before the guitar arrives.</summary>
    [HttpDelete("{id}/label")]
    public async Task<IActionResult> RemoveLabel(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanUploadLabel(req)) return Refuse("remove the label for", req);
        if (req.Shipping.LabelUrl == null) return BadRequest(new { error = "No label has been uploaded yet" });

        req.Shipping.LabelUrl = null;
        req.Shipping.LabelUploadedAt = null;
        await _mongoDbService.UpdateTradeInRequestAsync(req);
        await _fileStorage.DeletePrefixAsync(LabelPrefix(req));
        return Ok(new { id = req.Id });
    }

    /// <summary>Sends the "label is ready" email again, e.g. for a label uploaded before that email existed.</summary>
    [HttpPost("{id}/label-email")]
    public async Task<IActionResult> ResendLabelEmail(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (req.Shipping.LabelUrl == null) return BadRequest(new { error = "No label has been uploaded yet" });
        if (req.Status != TradeInStatus.Accepted) return Refuse("email the label for", req);

        await _emailService.SendTradeInLabelReadyAsync(req.Email, req.Id!, req.Brand, req.Model, req.Shipping.CustomsUrl != null);
        return Ok(new { id = req.Id, sentTo = req.Email });
    }

    /// <summary>Backs out a mistaken "Mark Received": the trade-in goes back to accepted, label and all.</summary>
    [HttpPost("{id}/undo-received")]
    public async Task<IActionResult> UndoReceived(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanUndoReceive(req)) return Refuse("undo received on", req);
        req.Shipping.ReceivedAt = null;
        req.Status = TradeInStatus.Accepted;
        await _mongoDbService.UpdateTradeInRequestAsync(req);
        return Ok(new { id = req.Id });
    }

    [HttpPost("{id}/mark-received")]
    public async Task<IActionResult> MarkReceived(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanReceive(req)) return Refuse("mark received", req);
        req.Shipping.ReceivedAt = DateTime.UtcNow;
        req.Status = TradeInStatus.Received;
        await _mongoDbService.UpdateTradeInRequestAsync(req);
        _ = _emailService.SendTradeInReceivedAsync(req.Email, req.Id!, req.Brand, req.Model);
        return Ok(new { id = req.Id });
    }

    [HttpPost("{id}/mark-inspected")]
    public async Task<IActionResult> MarkInspected(string id, [FromBody] MarkInspectedRequest request)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanInspect(req)) return Refuse("mark inspected", req);
        req.Shipping.InspectedAt = DateTime.UtcNow;
        req.Shipping.InspectionNotes = request?.Notes;
        req.Status = TradeInStatus.Inspected;
        await _mongoDbService.UpdateTradeInRequestAsync(req);
        _ = _emailService.SendTradeInInspectedAsync(req.Email, req.Id!, req.Brand, req.Model);
        return Ok(new { id = req.Id });
    }

    [HttpPost("{id}/complete")]
    public async Task<IActionResult> Complete(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanComplete(req)) return Refuse("complete", req);

        var accepted = req.Offers.LastOrDefault(o => o.AcceptedAt != null);
        if (accepted == null) return BadRequest(new { error = "No accepted offer" });

        req.Payout.CompletedAt = DateTime.UtcNow;
        req.Status = TradeInStatus.Completed;

        // No payout happens here. A credit trade-in is paid by the admin adding store
        // credit on the customer's account page — the one place credit is ever issued,
        // so a trade can't be counted again somewhere else. Cash still needs mark-paid.
        await _mongoDbService.UpdateTradeInRequestAsync(req);
        return Ok(new { id = req.Id });
    }

    [HttpPost("{id}/mark-paid")]
    public async Task<IActionResult> MarkPaid(string id, [FromBody] MarkPaidRequest request)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        var accepted = req.Offers.LastOrDefault(o => o.AcceptedAt != null);
        if (accepted == null || accepted.AcceptedType != TradeInOfferType.Cash)
            return BadRequest(new { error = "Not a cash trade-in" });
        if (req.Payout.PaidAt != null)
            return BadRequest(new { error = "This trade-in is already marked paid" });
        if (!TradeInRules.CanMarkPaid(req)) return Refuse("mark paid", req);

        req.Payout.PaidAt = DateTime.UtcNow;
        req.Payout.PaypalTransactionId = request.PaypalTransactionId;
        await _mongoDbService.UpdateTradeInRequestAsync(req);
        _ = _emailService.SendTradeInPaymentSentAsync(req.Email, req.Brand, req.Model,
            accepted.CashOffer, request.PaypalTransactionId);
        return Ok(new { id = req.Id });
    }

    [HttpPost("{id}/cancel")]
    public async Task<IActionResult> Cancel(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (!TradeInRules.CanAdminCancel(req)) return Refuse("cancel", req);
        req.Status = TradeInStatus.Cancelled;
        await _mongoDbService.UpdateTradeInRequestAsync(req);
        return Ok(new { id = req.Id });
    }

    [HttpPatch("{id}")]
    public async Task<IActionResult> Edit(string id, [FromBody] AdminEditTradeInRequest request)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });

        if (request.Condition != null)
        {
            if (!TradeInRules.Conditions.Contains(request.Condition))
                return BadRequest(new { error = "Invalid condition" });
            req.Condition = request.Condition;
        }
        if (request.Brand != null && request.Brand.Length > 100)
            return BadRequest(new { error = "Brand must be 100 characters or fewer" });
        if (request.Model != null && request.Model.Length > 100)
            return BadRequest(new { error = "Model must be 100 characters or fewer" });
        if (request.Notes != null && request.Notes.Length > 1000)
            return BadRequest(new { error = "Notes must be 1000 characters or fewer" });
        if (request.Brand != null) req.Brand = request.Brand.Trim();
        if (request.Model != null) req.Model = request.Model.Trim();
        if (request.Notes != null) req.Notes = request.Notes.Trim();

        await _mongoDbService.UpdateTradeInRequestAsync(req);
        return Ok(new { id = req.Id });
    }

    [HttpPost("{id}/reject")]
    public async Task<IActionResult> Reject(string id, [FromBody] RejectTradeInRequest request)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });
        if (req.Status != TradeInStatus.Submitted || req.Offers.Count > 0)
            return BadRequest(new { error = "Can only decline a request that has no offers yet" });

        req.Status = TradeInStatus.Rejected;
        await _mongoDbService.UpdateTradeInRequestAsync(req);

        _ = _emailService.SendTradeInRejectedByAdminAsync(req.Email, req.Brand, req.Model, request?.Reason);
        return Ok(new { id = req.Id });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        var req = await _mongoDbService.GetTradeInRequestByIdAsync(id);
        if (req == null) return NotFound(new { error = "Not found" });

        var ok = await _mongoDbService.DeleteTradeInRequestAsync(id);
        if (!ok) return StatusCode(500, new { error = "Delete failed" });

        // Best-effort cleanup of uploaded files for this trade-in
        try
        {
            await _fileStorage.DeletePrefixAsync($"trade-ins/{id}/");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clean up files for deleted trade-in {Id}", id);
        }

        return Ok(new { id });
    }
}
