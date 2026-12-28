using GuitarDb.API.Helpers;

namespace GuitarDb.API.Services;

public static class ReceiptRules
{
    /// <summary>Well under MongoDB's 16MB document limit, and plenty for a PDF or a phone photo.</summary>
    public const int MaxBytes = 8 * 1024 * 1024;
    public const int MaxPerTransaction = 10;

    /// <summary>What the file really is, from its bytes: a PDF or an image. Null for anything else.</summary>
    public static (string ContentType, string Extension)? TypeOf(ReadOnlySpan<byte> data) =>
        data.StartsWith("%PDF-"u8) ? ("application/pdf", ".pdf") : ImageSniffer.Sniff(data);

    /// <summary>The uploaded name without any path or control characters, ending in the file's real type.</summary>
    public static string SafeName(string? name, string extension)
    {
        var last = (name ?? "").Replace('\\', '/').Split('/')[^1];
        var stem = new string(Path.GetFileNameWithoutExtension(last).Where(c => !char.IsControl(c) && c != '"').ToArray()).Trim();
        if (stem.Length == 0) stem = "receipt";
        return (stem.Length > 100 ? stem[..100] : stem) + extension;
    }
}
