namespace GuitarDb.API.Helpers;

/// <summary>
/// Works out what an uploaded file really is from its first bytes. The content type and
/// file name on an upload are whatever the sender typed, so neither is trusted to decide
/// what gets stored in the public bucket or what extension it is stored under.
/// </summary>
public static class ImageSniffer
{
    /// <summary>
    /// The real type of an uploaded image and the extension to store it under, or null
    /// when the file is not a JPEG, PNG, GIF or WebP.
    /// </summary>
    public static async Task<(string ContentType, string Extension)?> SniffAsync(IFormFile file)
    {
        var header = new byte[12];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);
        return Sniff(header.AsSpan(0, read));
    }

    public static (string ContentType, string Extension)? Sniff(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
            return ("image/jpeg", ".jpg");

        if (header.Length >= 8 && header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return ("image/png", ".png");

        if (header.Length >= 6 && (header[..6].SequenceEqual("GIF87a"u8) || header[..6].SequenceEqual("GIF89a"u8)))
            return ("image/gif", ".gif");

        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header.Slice(8, 4).SequenceEqual("WEBP"u8))
            return ("image/webp", ".webp");

        return null;
    }
}
