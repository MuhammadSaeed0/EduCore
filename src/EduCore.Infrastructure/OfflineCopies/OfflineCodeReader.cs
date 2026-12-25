using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using EduCore.Domain.OfflineCopies;
using Microsoft.Extensions.Configuration;

namespace EduCore.Infrastructure.OfflineCopies;

/// <summary>
/// The public half of the seller's key (P-256, base64url as in a JWK). It can only check codes, not
/// make them, and every copy already sold carries it, so it must match the offline repo's
/// <c>src/app/core/license-key.ts</c>.
/// </summary>
public sealed record OfflinePublicKey(string X, string Y)
{
    public const string Section = "OfflineCopies:PublicKey";

    public static OfflinePublicKey Seller { get; } =
        new("U8B7QieViilw93w9DnIsou1bN3odgl5fS6feMLmRoK8", "wfxh5aKy3iFqFyX8cZoVmGHY5--F0co2GYFHmIWpkFA");

    /// <summary>The seller's key unless the settings name another pair (tests and trial sites).</summary>
    public static OfflinePublicKey From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(Section);
        return section["X"] is { Length: > 0 } x && section["Y"] is { Length: > 0 } y ? new OfflinePublicKey(x, y) : Seller;
    }

    /// <summary>True when the seller's private key signed these bytes (ECDSA, SHA-256, r then s).</summary>
    public bool Verifies(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = Base64Url.DecodeFromChars(X), Y = Base64Url.DecodeFromChars(Y) },
        });
        return signature.Length == 64
            && key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }
}

/// <summary>What an activation code says. Null device: any; null expires: no end.</summary>
public sealed record OfflineLicence(int Version, Guid Id, string Name, DateOnly Issued, DateOnly? Expires, string? Device);

/// <summary>
/// Reads an activation code of the offline copy: <c>EC1.&lt;payload&gt;.&lt;signature&gt;</c>, both base64url, the
/// payload JSON <c>{ v, id, name, issued, expires?, device? }</c>. The same rules as the copy itself
/// (<c>license.ts</c> in the offline repo): version 1 codes have no device and no end.
/// </summary>
public sealed class OfflineCodeReader(OfflinePublicKey publicKey)
{
    private const string Prefix = "EC1";

    /// <summary>The code without the spaces and line breaks a message may have put in it.</summary>
    public static string Clean(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return string.Concat(code.Where(c => !char.IsWhiteSpace(c)));
    }

    /// <summary>The code's terms when the seller's key signed them and they make sense; null for anything else.</summary>
    public OfflineLicence? Read(string code)
    {
        var parts = Clean(code).Split('.');
        if (parts.Length != 3 || parts[0] != Prefix || parts.Sum(p => p.Length) + 2 > OfflineCode.CodeMaxLength
            || !Base64Url.IsValid(parts[1]) || !Base64Url.IsValid(parts[2]))
        {
            return null;
        }

        var data = Base64Url.DecodeFromChars(parts[1]);
        return publicKey.Verifies(data, Base64Url.DecodeFromChars(parts[2])) ? ReadPayload(data) : null;
    }

    private static OfflineLicence? ReadPayload(byte[] data)
    {
        try
        {
            using var json = JsonDocument.Parse(data);
            var payload = json.RootElement;
            if (payload.ValueKind != JsonValueKind.Object
                || !payload.TryGetProperty("v", out var v) || v.ValueKind != JsonValueKind.Number
                || !v.TryGetInt32(out var version) || version is not (1 or 2)
                || !Guid.TryParse(Text(payload, "id"), out var id)
                || Text(payload, "name") is not { } name || string.IsNullOrWhiteSpace(name) || name.Length > OfflineCode.CustomerNameMaxLength
                || !TryDate(Text(payload, "issued"), out var issued))
            {
                return null;
            }

            DateOnly? expires = null;
            string? device = null;
            if (version == 2)
            {
                if (payload.TryGetProperty("expires", out _))
                {
                    if (!TryDate(Text(payload, "expires"), out var last) || last < issued)
                    {
                        // The offline tool can make a code that has already ended, for its tests; it opens nothing.
                        return null;
                    }

                    expires = last;
                }

                if (payload.TryGetProperty("device", out _))
                {
                    device = Text(payload, "device");
                    if (!OfflineDevice.IsValid(device))
                    {
                        return null;
                    }
                }
            }

            return new OfflineLicence(version, id, name, issued, expires, device);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement payload, string name) =>
        payload.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool TryDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}

/// <summary>
/// A customer's device number: fifteen symbols of Crockford's base 32 (no I, L, O or U) and a Luhn
/// mod 32 check symbol, so one with a typo is known before a code is made for a device that does not exist.
/// </summary>
public static class OfflineDevice
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static bool IsValid(string? id) =>
        id is { Length: OfflineCode.DeviceIdLength } && id.All(Alphabet.Contains) && CheckSymbol(id[..^1]) == id[^1];

    private static char CheckSymbol(string body)
    {
        var factor = 2;
        var sum = 0;
        for (var i = body.Length - 1; i >= 0; i--)
        {
            var product = factor * Alphabet.IndexOf(body[i], StringComparison.Ordinal);
            sum += (product / 32) + (product % 32);
            factor = factor == 2 ? 1 : 2;
        }

        return Alphabet[(32 - (sum % 32)) % 32];
    }
}
