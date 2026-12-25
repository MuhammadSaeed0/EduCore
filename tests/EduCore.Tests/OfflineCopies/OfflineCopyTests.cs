using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.OfflineCopies;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.OfflineCopies;

/// <summary>
/// The offline copy on the platform site: the seller's key kept sealed, the codes made with it and
/// the file customers get. Accounts with full access only, and never a centre.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class OfflineCopyTests(ApiFixture fixture)
{
    private const string Base = "/api/platform/offline";
    private const string Codes = Base + "/codes";
    private const string Import = Base + "/codes/import";
    private const string Key = Base + "/key";
    private const string Package = Base + "/package";

    private async Task<BrowserSession> SignInAsync(string host, string email)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(email, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> AdminAsync() => SignInAsync(ApiFixture.PlatformHost, "admin@platform.test");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using (response)
        {
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            var value = await response.Content.ReadFromJsonAsync<T>();
            Assert.NotNull(value);
            return value;
        }
    }

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? [.. codes.EnumerateArray().Select(c => c.GetString()!)]
                : [];
        }
    }

    private static MultipartFormDataContent File(byte[] data, string name = "EduCore-Offline-2026-12-26.zip")
    {
        var file = new ByteArrayContent(data);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        return new MultipartFormDataContent { { file, "file", name } };
    }

    private static byte[] Zip(params string[] entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                writer.Write(entry);
            }
        }

        return stream.ToArray();
    }

    private static readonly string[] CopyFiles =
        ["EduCore-Offline/EduCore.cmd", "EduCore-Offline/README.html", "EduCore-Offline/app/index.html", "EduCore-Offline/launcher/server.ps1"];

    // ---- Who reaches it -------------------------------------------------------------------------

    [Theory]
    [InlineData("GET", Base)]
    [InlineData("PUT", Key)]
    [InlineData("DELETE", Key)]
    [InlineData("GET", Codes)]
    [InlineData("POST", Codes)]
    [InlineData("POST", Import)]
    [InlineData("GET", Package)]
    [InlineData("PUT", Package)]
    public async Task Only_accounts_with_full_access_reach_it_and_only_on_the_platform_site(string method, string path)
    {
        var verb = new HttpMethod(method);
        // A new one each time: sending a form uses it up.
        object? Body() => verb == HttpMethod.Get || verb == HttpMethod.Delete ? null : path == Package ? File(Zip(CopyFiles)) : new { };

        using var anonymous = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        await anonymous.StartAsync();
        using (var response = await anonymous.SendAsync(verb, path, Body()))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var platformOperator = await SignInAsync(ApiFixture.PlatformHost, "operator@platform.test");
        using (var response = await platformOperator.SendAsync(verb, path, Body()))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using (var response = await manager.SendAsync(verb, path, Body()))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    // ---- The seller's key -----------------------------------------------------------------------

    [Fact]
    public async Task The_sealed_key_is_kept_as_sent_replaced_and_removed()
    {
        using var admin = await AdminAsync();
        var before = await ReadAsync<OfflineOverview>(await admin.GetAsync(Base));
        Assert.Equal(new OfflinePublicKey(fixture.OfflineKey.X, fixture.OfflineKey.Y), before.PublicKey);

        var cipher = Enumerable.Repeat((byte)7, 154).ToArray();
        var saved = await ReadAsync<OfflineOverview>(await admin.SendAsync(HttpMethod.Put, Key, fixture.OfflineKey.SealedKey(cipher: cipher)));
        Assert.NotNull(saved.Key);
        Assert.Equal(cipher, saved.Key.Cipher);
        Assert.Equal(600_000, saved.Key.Iterations);
        Assert.Equal("Platform Admin", saved.Key.UpdatedBy);

        var again = await ReadAsync<OfflineOverview>(await admin.SendAsync(HttpMethod.Put, Key, fixture.OfflineKey.SealedKey(iterations: 700_000)));
        Assert.Equal(700_000, again.Key?.Iterations);

        using (var read = await admin.GetAsync(Base))
        {
            // The sealed key is not left in the browser's cache.
            Assert.True(read.Headers.CacheControl?.NoStore);
        }

        Assert.Null((await ReadAsync<OfflineOverview>(await admin.SendAsync(HttpMethod.Delete, Key, null))).Key);
        Assert.Null((await ReadAsync<OfflineOverview>(await admin.GetAsync(Base))).Key);

        await using var db = fixture.CreateDbContext();
        var trail = await db.AuditEntries.Where(e => e.CentreId == null && e.Action.StartsWith("platform.offline_key")).ToListAsync();
        Assert.Contains(trail, e => e.Action == AuditActions.OfflineKeySet);
        Assert.Contains(trail, e => e.Action == AuditActions.OfflineKeyRemoved);
        Assert.All(trail, e => Assert.Null(e.Details));
    }

    [Fact]
    public async Task A_key_that_customers_copies_do_not_trust_is_refused()
    {
        using var admin = await AdminAsync();
        using var other = new OfflineTestKey();
        Assert.Equal(["wrong_key"], await ErrorsAsync(await admin.SendAsync(HttpMethod.Put, Key, other.SealedKey()), "key"));
        // The proof covers the sealed bytes: it cannot be put on others.
        Assert.Equal(["wrong_key"], await ErrorsAsync(await admin.SendAsync(HttpMethod.Put, Key, fixture.OfflineKey.SealedKey(signedBy: other)), "key"));
        Assert.Equal(["required"], await ErrorsAsync(await admin.SendAsync(HttpMethod.Put, Key, new { }), "key"));
        // A key sealed with too little work to guess the passphrase is not kept.
        Assert.Equal(["out_of_range"], await ErrorsAsync(await admin.SendAsync(HttpMethod.Put, Key, fixture.OfflineKey.SealedKey(iterations: 1000)), "key"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await admin.SendAsync(HttpMethod.Put, Key, fixture.OfflineKey.SealedKey(cipher: new byte[5000])), "key"));
    }

    // ---- Codes ----------------------------------------------------------------------------------

    [Fact]
    public async Task A_code_made_with_the_key_is_kept_with_what_it_says()
    {
        using var admin = await AdminAsync();
        var id = Guid.NewGuid();
        var code = fixture.OfflineKey.Code("سنتر النور", id: id);
        var saved = await ReadAsync<OfflineCodeView>(await admin.PostAsync(Codes, new { code, note = "  اتدفع 1500  " }), HttpStatusCode.Created);
        Assert.Equal(("سنتر النور", OfflineTestKey.Device, "اتدفع 1500", code, "Platform Admin"), (saved.Name, saved.Device, saved.Note, saved.Code, saved.CreatedBy));
        Assert.Equal((new DateOnly(2026, 12, 26), new DateOnly(2027, 6, 30)), (saved.IssuedOn, saved.ExpiresOn));

        var list = await ReadAsync<OfflineCodeList>(await admin.GetAsync(Codes));
        Assert.Contains(saved, list.Codes);
        Assert.True(list.Total >= 1);

        Assert.Equal(["duplicate"], await ErrorsAsync(await admin.PostAsync(Codes, new { code }), "code", HttpStatusCode.Conflict));

        await using var db = fixture.CreateDbContext();
        var row = saved.Id.ToString(CultureInfo.InvariantCulture);
        var entry = await db.AuditEntries.SingleAsync(e => e.Action == AuditActions.OfflineCodeMade && e.EntityRef == row);
        Assert.Contains("سنتر النور", JsonDocument.Parse(entry.Details!).RootElement.GetProperty("name").GetString(), StringComparison.Ordinal);
        // The code itself opens a copy: the trail names the customer, not the code.
        Assert.DoesNotContain(code, entry.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_a_code_signed_with_the_sellers_key_is_kept()
    {
        using var admin = await AdminAsync();
        using var other = new OfflineTestKey();
        Assert.Equal(["invalid_code"], await ErrorsAsync(await admin.PostAsync(Codes, new { code = other.Code() }), "code"));
        Assert.Equal(["required"], await ErrorsAsync(await admin.PostAsync(Codes, new { }), "code"));
        Assert.Equal(["too_long"], await ErrorsAsync(await admin.PostAsync(Codes, new { code = fixture.OfflineKey.Code(), note = new string('x', 301) }), "note"));
    }

    [Fact]
    public async Task The_old_log_is_taken_in_once_and_its_bad_lines_are_counted()
    {
        using var admin = await AdminAsync();
        using var other = new OfflineTestKey();
        var first = fixture.OfflineKey.Code("من السجل 1");
        var second = fixture.OfflineKey.Code("من السجل 2", device: null, expires: null);
        var codes = new object[]
        {
            new { code = first, note = "ملاحظة", at = "2026-12-24T09:30:00.123Z" },
            new { code = second, note = "", at = (string?)null },
            new { code = first, note = "نفس الكود", at = (string?)null },
            new { code = other.Code(), note = "", at = (string?)null },
            new { code = (string?)null, note = "", at = (string?)null },
        };
        Assert.Equal(new OfflineImportResult(2, 1, 2), await ReadAsync<OfflineImportResult>(await admin.PostAsync(Import, new { codes })));
        Assert.Equal(new OfflineImportResult(0, 3, 2), await ReadAsync<OfflineImportResult>(await admin.PostAsync(Import, new { codes })));

        var list = (await ReadAsync<OfflineCodeList>(await admin.GetAsync(Codes))).Codes;
        var kept = Assert.Single(list, c => c.Code == first);
        Assert.Equal((new DateTime(2026, 12, 24, 9, 30, 0), "ملاحظة"), (kept.CreatedAtUtc, kept.Note));
        Assert.Equal((null, null), (list.Single(c => c.Code == second).Device, list.Single(c => c.Code == second).ExpiresOn));
        // Newest first, by when each code was made.
        Assert.Equal(list.OrderByDescending(c => c.CreatedAtUtc).ThenByDescending(c => c.Id).Select(c => c.Id), list.Select(c => c.Id));

        Assert.Equal(["required"], await ErrorsAsync(await admin.PostAsync(Import, new { codes = Array.Empty<object>() }), "codes"));
        Assert.Equal(["too_many"], await ErrorsAsync(await admin.PostAsync(Import, new { codes = Enumerable.Repeat(new { code = "x" }, 5001) }), "codes"));
    }

    // ---- The file customers get -----------------------------------------------------------------

    [Fact]
    public async Task The_customers_file_is_uploaded_replaced_and_downloaded_as_it_was()
    {
        using var admin = await AdminAsync();
        await ReadAsync<OfflineOverview>(await admin.SendAsync(HttpMethod.Put, Package, File(Zip(CopyFiles), "old.zip")));
        var data = Zip([.. CopyFiles, "EduCore-Offline/app/main.js"]);
        var saved = await ReadAsync<OfflineOverview>(await admin.SendAsync(HttpMethod.Put, Package, File(data)));
        Assert.NotNull(saved.Package);
        Assert.Equal(("EduCore-Offline-2026-12-26.zip", data.Length, "Platform Admin"), (saved.Package.FileName, saved.Package.Size, saved.Package.UploadedBy));

        using var download = await admin.GetAsync(Package);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/zip", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("EduCore-Offline-2026-12-26.zip", download.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal(data, await download.Content.ReadAsByteArrayAsync());

        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.OfflinePackages.CountAsync());
        Assert.True(await db.AuditEntries.AnyAsync(e => e.Action == AuditActions.OfflinePackageSet && e.EntityRef == "EduCore-Offline-2026-12-26.zip"));
    }

    [Fact]
    public async Task A_file_that_is_not_the_copy_or_holds_a_secret_is_refused()
    {
        using var admin = await AdminAsync();
        async Task<string[]> Upload(HttpContent content) => await ErrorsAsync(await admin.SendAsync(HttpMethod.Put, Package, content), "file");

        Assert.Equal(["invalid_package"], await Upload(File("not a zip"u8.ToArray())));
        Assert.Equal(["invalid_package"], await Upload(File(Zip("EduCore-Offline/app/index.html"))));
        Assert.Equal(["invalid_package"], await Upload(File([])));
        Assert.Equal(["unsafe_package"], await Upload(File(Zip([.. CopyFiles, "EduCore-Offline/private-key.PEM"]))));
        Assert.Equal(["unsafe_package"], await Upload(File(Zip([.. CopyFiles, "EduCore-Offline/app/data.sqlite3"]))));
        Assert.Equal(["unsafe_package"], await Upload(File(Zip([.. CopyFiles, "EduCore-Offline/issued.jsonl"]))));
        Assert.Equal(["too_large"], await Upload(File(new byte[OfflinePackageFile.MaxBytes + 1])));
        Assert.Equal(["required"], await Upload(new MultipartFormDataContent { { new StringContent("x"), "other" } }));
    }

    [Fact]
    public async Task A_name_that_is_not_a_plain_zip_name_is_replaced()
    {
        using var admin = await AdminAsync();
        var saved = await ReadAsync<OfflineOverview>(await admin.SendAsync(HttpMethod.Put, Package, File(Zip(CopyFiles), "نسخة.exe")));
        Assert.Equal("EduCore-Offline.zip", saved.Package?.FileName);
    }
}
