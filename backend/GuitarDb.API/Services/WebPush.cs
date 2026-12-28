using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GuitarDb.API.Models;
using Microsoft.IdentityModel.Tokens;

namespace GuitarDb.API.Services;

/// <summary>
/// Sends pop-ups to the owner's phone and browsers through the browser makers' own push
/// services (Web Push). Needs the shop's key pair in Push:PublicKey and Push:PrivateKey;
/// without it nothing is sent and the site says pop-ups are not set up.
/// </summary>
public class WebPushSender
{
    private readonly HttpClient _http;
    private readonly ILogger<WebPushSender> _logger;
    private readonly string? _privateKey;
    private readonly string _subject;

    public WebPushSender(HttpClient http, IConfiguration configuration, ILogger<WebPushSender> logger)
    {
        _http = http;
        _logger = logger;
        PublicKey = configuration["Push:PublicKey"];
        _privateKey = configuration["Push:PrivateKey"];
        _subject = configuration["FrontendUrl"] is { } url && url.StartsWith("https://")
            ? url
            : "https://lukesguitarshop.com";
    }

    public string? PublicKey { get; }

    public bool Enabled => !string.IsNullOrEmpty(PublicKey) && !string.IsNullOrEmpty(_privateKey);

    /// <summary>False when the push service says this device is gone and should be forgotten.</summary>
    public async Task<bool> SendAsync(PushDevice device, object payload)
    {
        var endpoint = new Uri(device.Endpoint);
        var body = WebPushCrypto.Encrypt(
            JsonSerializer.SerializeToUtf8Bytes(payload),
            Base64UrlEncoder.DecodeBytes(device.P256dh),
            Base64UrlEncoder.DecodeBytes(device.Auth));

        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/octet-stream");
        request.Content.Headers.ContentEncoding.Add("aes128gcm");
        request.Headers.Add("TTL", "86400");
        request.Headers.Add("Urgency", "high");
        var token = WebPushCrypto.SignToken(endpoint, _subject, PublicKey!, _privateKey!, DateTimeOffset.UtcNow.AddHours(12));
        request.Headers.TryAddWithoutValidation("Authorization", $"vapid t={token}, k={PublicKey}");

        using var response = await _http.SendAsync(request);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return false;
        if (!response.IsSuccessStatusCode)
            _logger.LogWarning("Push service {Host} answered HTTP {Status}", endpoint.Host, (int)response.StatusCode);
        return true;
    }
}

/// <summary>The two standards behind Web Push: RFC 8291 (encryption) and RFC 8292 (the sender's signature).</summary>
public static class WebPushCrypto
{
    private const int RecordSize = 4096;

    public static byte[] Encrypt(byte[] message, byte[] devicePublicKey, byte[] deviceAuth)
    {
        using var sender = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(message, devicePublicKey, deviceAuth, sender, RandomNumberGenerator.GetBytes(16));
    }

    public static byte[] Encrypt(byte[] message, byte[] devicePublicKey, byte[] deviceAuth, ECDiffieHellman sender, byte[] salt)
    {
        using var device = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = Point(devicePublicKey) });
        var secret = sender.DeriveRawSecretAgreement(device.PublicKey);
        var q = sender.ExportParameters(false).Q;
        byte[] senderPublicKey = [4, .. q.X!, .. q.Y!];

        var keyMaterial = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, deviceAuth,
            [.. "WebPush: info\0"u8, .. devicePublicKey, .. senderPublicKey]);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, keyMaterial, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, keyMaterial, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

        byte[] record = [.. message, 2]; // 2 marks the last (here the only) record
        var encrypted = new byte[record.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, tag.Length)) aes.Encrypt(nonce, record, encrypted, tag);

        var size = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, RecordSize);
        return [.. salt, .. size, (byte)senderPublicKey.Length, .. senderPublicKey, .. encrypted, .. tag];
    }

    public static string SignToken(Uri endpoint, string subject, string publicKey, string privateKey, DateTimeOffset expires)
    {
        var header = Base64UrlEncoder.Encode("""{"typ":"JWT","alg":"ES256"}""");
        var claims = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new
        {
            aud = endpoint.GetLeftPart(UriPartial.Authority),
            exp = expires.ToUnixTimeSeconds(),
            sub = subject
        }));
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = Point(Base64UrlEncoder.DecodeBytes(publicKey)),
            D = Base64UrlEncoder.DecodeBytes(privateKey)
        });
        var signature = key.SignData(Encoding.ASCII.GetBytes($"{header}.{claims}"), HashAlgorithmName.SHA256);
        return $"{header}.{claims}.{Base64UrlEncoder.Encode(signature)}";
    }

    /// <summary>True for a key and secret of the right shape, so a bad subscription is refused when it is saved.</summary>
    public static bool IsDeviceKey(string? publicKey, string? auth)
    {
        try
        {
            var point = Base64UrlEncoder.DecodeBytes(publicKey);
            if (point.Length != 65 || point[0] != 4 || Base64UrlEncoder.DecodeBytes(auth).Length != 16) return false;
            using var _ = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = Point(point) });
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    private static ECPoint Point(byte[] key) => new() { X = key[1..33], Y = key[33..65] };
}
