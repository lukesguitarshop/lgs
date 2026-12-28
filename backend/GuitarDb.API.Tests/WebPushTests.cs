using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GuitarDb.API.Services;
using Microsoft.IdentityModel.Tokens;

namespace GuitarDb.API.Tests;

public class WebPushTests
{
    private const string DevicePublic = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
    private const string DeviceAuth = "BTBZMqHH6r4Tts7J_aSIgg";
    private const string SenderPublic = "BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8";
    private const string SenderPrivate = "yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw";

    private static ECParameters Sender()
    {
        var point = Base64UrlEncoder.DecodeBytes(SenderPublic);
        return new()
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new() { X = point[1..33], Y = point[33..65] },
            D = Base64UrlEncoder.DecodeBytes(SenderPrivate)
        };
    }

    /// <summary>The worked example in RFC 8291, section 5.</summary>
    [Fact]
    public void Encrypts_exactly_as_the_standard_says()
    {
        using var sender = ECDiffieHellman.Create(Sender());

        var body = WebPushCrypto.Encrypt(Encoding.UTF8.GetBytes("When I grow up, I want to be a watermelon"),
            Base64UrlEncoder.DecodeBytes(DevicePublic), Base64UrlEncoder.DecodeBytes(DeviceAuth),
            sender, Base64UrlEncoder.DecodeBytes("DGv6ra1nlYgDCS1FRnbzlw"));

        Assert.Equal(
            "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN",
            Base64UrlEncoder.Encode(body));
    }

    [Fact]
    public void The_token_is_signed_for_the_push_service_it_is_sent_to()
    {
        var token = WebPushCrypto.SignToken(new Uri("https://push.example.net/send/abc?x=1"), "https://lukesguitarshop.com",
            SenderPublic, SenderPrivate, DateTimeOffset.FromUnixTimeSeconds(1800000000));

        var parts = token.Split('.');
        var claims = JsonDocument.Parse(Base64UrlEncoder.Decode(parts[1])).RootElement;
        Assert.Equal("https://push.example.net", claims.GetProperty("aud").GetString());
        Assert.Equal(1800000000, claims.GetProperty("exp").GetInt64());
        using var key = ECDsa.Create(Sender());
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"),
            Base64UrlEncoder.DecodeBytes(parts[2]), HashAlgorithmName.SHA256));
    }

    [Theory]
    [InlineData(DevicePublic, DeviceAuth, true)]
    [InlineData(DevicePublic, "short", false)]
    [InlineData("not a key", DeviceAuth, false)]
    [InlineData(null, null, false)]
    public void Only_real_browser_keys_are_accepted(string? key, string? auth, bool ok) =>
        Assert.Equal(ok, WebPushCrypto.IsDeviceKey(key, auth));
}
