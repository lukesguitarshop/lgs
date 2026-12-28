using GuitarDb.API.Attributes;
using GuitarDb.API.Models;
using GuitarDb.API.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;

namespace GuitarDb.API.Controllers;

/// <summary>Receipts attached to transactions. Admin only, including reading the files.</summary>
[ApiController]
[Route("api/admin/transactions/{transactionId}/receipts")]
[AdminAuthorize]
public class AdminReceiptsController : ControllerBase
{
    // Room for the multipart wrapping around a file of the largest size.
    private const int MaxRequestBytes = ReceiptRules.MaxBytes + 64 * 1024;

    private readonly MongoDbService _db;

    public AdminReceiptsController(MongoDbService db) => _db = db;

    [HttpGet]
    public async Task<IActionResult> List(string transactionId)
    {
        if (!ObjectId.TryParse(transactionId, out _)) return NotFound(new { error = "Transaction not found" });
        return Ok((await _db.GetReceiptsAsync(transactionId)).Select(Summary));
    }

    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<IActionResult> Upload(string transactionId, IFormFile file)
    {
        if (!ObjectId.TryParse(transactionId, out _) || await _db.GetTransactionByIdAsync(transactionId) == null)
            return NotFound(new { error = "Transaction not found" });
        if (file.Length == 0) return BadRequest(new { error = "That file is empty" });
        if (file.Length > ReceiptRules.MaxBytes) return BadRequest(new { error = "Receipts must be under 8MB" });
        if ((await _db.GetReceiptsAsync(transactionId)).Count >= ReceiptRules.MaxPerTransaction)
            return BadRequest(new { error = $"An entry can hold {ReceiptRules.MaxPerTransaction} receipts" });

        using var buffer = new MemoryStream((int)file.Length);
        await file.CopyToAsync(buffer);
        var data = buffer.ToArray();
        if (ReceiptRules.TypeOf(data) is not { } type)
            return BadRequest(new { error = "Receipts must be a PDF, JPEG, PNG, GIF or WebP" });

        var receipt = new TransactionReceipt
        {
            TransactionId = transactionId,
            FileName = ReceiptRules.SafeName(file.FileName, type.Extension),
            ContentType = type.ContentType,
            Size = data.Length,
            Data = data,
        };
        await _db.AddReceiptAsync(receipt);
        return Ok(Summary(receipt));
    }

    [HttpGet("{receiptId}")]
    public async Task<IActionResult> Download(string transactionId, string receiptId)
    {
        var receipt = await Find(transactionId, receiptId);
        if (receipt == null) return NotFound(new { error = "Receipt not found" });
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(receipt.Data, receipt.ContentType, receipt.FileName);
    }

    [HttpDelete("{receiptId}")]
    public async Task<IActionResult> Delete(string transactionId, string receiptId)
    {
        if (!ObjectId.TryParse(transactionId, out _) || !ObjectId.TryParse(receiptId, out _)
            || !await _db.DeleteReceiptAsync(transactionId, receiptId))
            return NotFound(new { error = "Receipt not found" });
        return Ok(new { message = "Receipt deleted" });
    }

    private async Task<TransactionReceipt?> Find(string transactionId, string receiptId) =>
        ObjectId.TryParse(transactionId, out _) && ObjectId.TryParse(receiptId, out _)
            ? await _db.GetReceiptAsync(transactionId, receiptId)
            : null;

    private static object Summary(TransactionReceipt r) =>
        new { id = r.Id, fileName = r.FileName, contentType = r.ContentType, size = r.Size, uploadedAt = r.UploadedAt };
}
