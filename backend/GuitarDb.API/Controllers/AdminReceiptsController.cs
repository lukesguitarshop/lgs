using GuitarDb.API.Attributes;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;

namespace GuitarDb.API.Controllers;

/// <summary>Receipts attached to transactions and extra expenses. Admin only, including reading the files.</summary>
[ApiController]
[Route("api/admin/transactions/{ownerId}/receipts")]
[Route("api/admin/extra-expenses/{ownerId}/receipts")]
[AdminAuthorize]
public class AdminReceiptsController : ControllerBase
{
    // Room for the multipart wrapping around a file of the largest size.
    private const int MaxRequestBytes = ReceiptRules.MaxBytes + 64 * 1024;

    private readonly MongoDbService _db;

    public AdminReceiptsController(MongoDbService db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> List(string ownerId)
    {
        if (!ObjectId.TryParse(ownerId, out _)) return NotFound(new { error = "Entry not found" });
        return Ok((await _db.GetReceiptsAsync(ownerId)).Select(Summary));
    }

    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<IActionResult> Upload(string ownerId, IFormFile file)
    {
        if (!ObjectId.TryParse(ownerId, out _) || !await OwnerExists(ownerId))
            return NotFound(new { error = "Entry not found" });
        if (file.Length == 0) return BadRequest(new { error = "That file is empty" });
        if (file.Length > ReceiptRules.MaxBytes) return BadRequest(new { error = "Receipts must be under 8MB" });
        if ((await _db.GetReceiptsAsync(ownerId)).Count >= ReceiptRules.MaxPerEntry)
            return BadRequest(new { error = $"An entry can hold {ReceiptRules.MaxPerEntry} receipts" });

        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer);
        var data = buffer.ToArray();
        if (ReceiptRules.TypeOf(data) is not { } type)
            return BadRequest(new { error = "Receipts must be a PDF, JPEG, PNG, GIF or WebP" });

        var receipt = new TransactionReceipt
        {
            OwnerId = ownerId,
            FileName = ReceiptRules.SafeName(file.FileName, type.Extension),
            ContentType = type.ContentType,
            Size = data.Length,
            Data = data,
        };
        await _db.AddReceiptAsync(receipt);
        return Ok(Summary(receipt));
    }

    [HttpGet("{receiptId}")]
    public async Task<IActionResult> Download(string ownerId, string receiptId)
    {
        var receipt = await Find(ownerId, receiptId);
        if (receipt == null) return NotFound(new { error = "Receipt not found" });
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(receipt.Data, receipt.ContentType, receipt.FileName);
    }

    [HttpDelete("{receiptId}")]
    public async Task<IActionResult> Delete(string ownerId, string receiptId)
    {
        if (!ObjectId.TryParse(ownerId, out _) || !ObjectId.TryParse(receiptId, out _)
            || !await _db.DeleteReceiptAsync(ownerId, receiptId))
            return NotFound(new { error = "Receipt not found" });
        return Ok(new { message = "Receipt deleted" });
    }

    private async Task<bool> OwnerExists(string ownerId) =>
        await _db.GetTransactionByIdAsync(ownerId) != null || await _db.GetExtraExpenseByIdAsync(ownerId) != null;

    private async Task<TransactionReceipt?> Find(string ownerId, string receiptId) =>
        ObjectId.TryParse(ownerId, out _) && ObjectId.TryParse(receiptId, out _)
            ? await _db.GetReceiptAsync(ownerId, receiptId)
            : null;

    private static object Summary(TransactionReceipt r) =>
        new { id = r.Id, fileName = r.FileName, contentType = r.ContentType, size = r.Size, uploadedAt = r.UploadedAt };
}
