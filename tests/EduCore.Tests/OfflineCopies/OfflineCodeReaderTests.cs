using System.Text;
using System.Text.Json.Nodes;
using EduCore.Infrastructure.OfflineCopies;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.OfflineCopies;

/// <summary>Reading an activation code: only the seller's signature counts, and only whole, sensible terms.</summary>
public sealed class OfflineCodeReaderTests : IDisposable
{
    /// <summary>
    /// Made by the offline repo's own tool with the seller's key, for a made-up device no browser can have.
    /// It proves that this reader and that tool agree on the format and that the built-in public key is the right one.
    /// </summary>
    private const string SellerCode =
        "EC1.eyJ2IjoyLCJpZCI6ImNhZDg3YmU1LTQwMmUtNDZlMy1iOTI1LTU0MzU2OGUzMTY5NyIsIm5hbWUiOiLYs9mG2KrYsSDYp9mE2KfYrtiq2KjYp9ixIiwiaXNzdWVkIjoiMjAyNi0xMi0yNSIsImV4cGlyZXMiOiIyMDI3LTA2LTMwIiwiZGV2aWNlIjoiSzdRMk05WEg0VFI4V0MzWCJ9.pnIga2mZVZoKdfRlkwWj-u1G963o7-c5w0BXB2BvJMN_wY34nPI_ogu5ieKNa0qld4QDBf3WC-hF-_4l4Bqcow";

    private readonly OfflineTestKey _key = new();

    private OfflineCodeReader Reader => new(new OfflinePublicKey(_key.X, _key.Y));

    public void Dispose() => _key.Dispose();

    [Fact]
    public void Reads_a_code_the_sellers_tool_made_with_the_built_in_public_key()
    {
        var licence = new OfflineCodeReader(OfflinePublicKey.Seller).Read(SellerCode);
        Assert.Equal(
            new OfflineLicence(2, Guid.Parse("cad87be5-402e-46e3-b925-543568e31697"), "سنتر الاختبار", new DateOnly(2026, 12, 25), new DateOnly(2027, 6, 30), OfflineTestKey.Device),
            licence);
        // The test site trusts its own key only.
        Assert.Null(Reader.Read(SellerCode));
    }

    [Fact]
    public void Reads_a_code_with_no_end_for_any_device_and_ignores_line_breaks_in_it()
    {
        var code = _key.Code(device: null, expires: null);
        var licence = Reader.Read(" " + code[..40] + "\r\n" + code[40..] + "\n");
        Assert.NotNull(licence);
        Assert.Null(licence.Device);
        Assert.Null(licence.Expires);
    }

    [Fact]
    public void Reads_a_version_1_code_as_open_to_any_device_whatever_else_it_says()
    {
        var licence = Reader.Read(_key.Code(new JsonObject
        {
            ["v"] = 1, ["id"] = Guid.NewGuid().ToString(), ["name"] = "قديم", ["issued"] = "2026-12-24", ["expires"] = "2026-12-25", ["device"] = OfflineTestKey.Device,
        }));
        Assert.NotNull(licence);
        Assert.Equal(1, licence.Version);
        Assert.Null(licence.Device);
        Assert.Null(licence.Expires);
    }

    [Fact]
    public void Refuses_a_code_that_was_changed_or_signed_by_someone_else()
    {
        using var other = new OfflineTestKey();
        var parts = _key.Code().Split('.');
        var changed = OfflineTestKey.Base64Url(Encoding.UTF8.GetBytes("{\"v\":2}"));
        Assert.Null(Reader.Read(other.Code()));
        Assert.Null(Reader.Read($"{parts[0]}.{changed}.{parts[2]}"));
        Assert.Null(Reader.Read($"{parts[0]}.{parts[1]}.{parts[2][..^4]}AAAA"));
        Assert.Null(Reader.Read($"EC2.{parts[1]}.{parts[2]}"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("EC1..")]
    [InlineData("EC1.%%%.%%%")]
    [InlineData("EC1.a.b.c")]
    public void Refuses_what_is_not_a_code(string text) => Assert.Null(Reader.Read(text));

    [Theory]
    [InlineData("v", 3)]
    [InlineData("v", "2")]
    [InlineData("id", "not-a-guid")]
    [InlineData("name", "   ")]
    [InlineData("name", 5)]
    [InlineData("issued", "2026-02-30")]
    [InlineData("expires", "30/06/2027")]
    [InlineData("expires", "2026-12-25")]
    [InlineData("device", "K7Q2M9XH4TR8WC3Y")]
    [InlineData("device", "K7Q2-M9XH-4TR8-WC3X")]
    public void Refuses_signed_terms_that_make_no_sense(string field, object value)
    {
        var payload = new JsonObject
        {
            ["v"] = 2, ["id"] = Guid.NewGuid().ToString(), ["name"] = "سنتر", ["issued"] = "2026-12-26", ["expires"] = "2027-01-26", ["device"] = OfflineTestKey.Device,
        };
        Assert.NotNull(Reader.Read(_key.Code(payload.DeepClone())));
        payload[field] = JsonValue.Create(value);
        Assert.Null(Reader.Read(_key.Code(payload)));
    }

    [Fact]
    public void Refuses_a_name_longer_than_the_app_shows_and_signed_text_that_is_not_json()
    {
        Assert.NotNull(Reader.Read(_key.Code(name: new string('ن', 120))));
        Assert.Null(Reader.Read(_key.Code(name: new string('ن', 121))));
        Assert.Null(Reader.Read(_key.CodeOf("EK1.600000.a.b.c"u8.ToArray())));
        Assert.Null(Reader.Read(_key.CodeOf("[1]"u8.ToArray())));
    }

    [Theory]
    [InlineData("0123456789ABCDEZ", true)]
    [InlineData("K7Q2M9XH4TR8WC3X", true)]
    [InlineData("K7Q2M9XH4TR8WC3", false)]
    [InlineData("K7Q2M9XH4TR8WCX3", false)]
    [InlineData("k7q2m9xh4tr8wc3x", false)]
    [InlineData("UUUUUUUUUUUUUUUU", false)]
    public void Knows_a_whole_device_number_by_its_check_symbol(string device, bool valid) =>
        Assert.Equal(valid, OfflineDevice.IsValid(device));
}
