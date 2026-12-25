using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace EduCore.Tests.Infrastructure;

/// <summary>
/// A throw-away seller's key for the offline copy's activation codes, made anew in each test run.
/// The seller's own private key is never needed: the test site trusts this one instead.
/// </summary>
public sealed class OfflineTestKey : IDisposable
{
    public const string Device = "K7Q2M9XH4TR8WC3X";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Default) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public string X => Base64Url(_key.ExportParameters(false).Q.X!);

    public string Y => Base64Url(_key.ExportParameters(false).Q.Y!);

    public byte[] Sign(byte[] data) =>
        _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    /// <summary>A version 2 code, as the seller's tools make them.</summary>
    public string Code(string name = "سنتر الاختبار", string? device = Device, string? expires = "2027-06-30", string issued = "2026-12-26", Guid? id = null)
    {
        var payload = new JsonObject
        {
            ["v"] = 2,
            ["id"] = (id ?? Guid.NewGuid()).ToString(),
            ["name"] = name,
            ["issued"] = issued,
        };
        if (expires is not null)
        {
            payload["expires"] = expires;
        }

        if (device is not null)
        {
            payload["device"] = device;
        }

        return Code(payload);
    }

    /// <summary>Signs any payload, right or wrong.</summary>
    public string Code(JsonNode payload) => CodeOf(Encoding.UTF8.GetBytes(payload.ToJsonString(Json)));

    public string CodeOf(byte[] data) => $"EC1.{Base64Url(data)}.{Base64Url(Sign(data))}";

    /// <summary>What the browser sends to keep the key on the site: sealed bytes and the proof that the sender holds the key.</summary>
    public object SealedKey(int iterations = 600_000, byte[]? cipher = null, OfflineTestKey? signedBy = null)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var iv = RandomNumberGenerator.GetBytes(12);
        cipher ??= RandomNumberGenerator.GetBytes(154);
        var text = string.Create(CultureInfo.InvariantCulture, $"EK1.{iterations}.{Base64Url(salt)}.{Base64Url(iv)}.{Base64Url(cipher)}");
        return new { iterations, salt, iv, cipher, proof = (signedBy ?? this).Sign(Encoding.UTF8.GetBytes(text)) };
    }

    public static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose() => _key.Dispose();
}
