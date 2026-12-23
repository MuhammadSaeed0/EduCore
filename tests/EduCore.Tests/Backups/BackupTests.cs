using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using EduCore.Domain.Auditing;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Backups;
using EduCore.Infrastructure.Persistence;
using EduCore.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Backups;

/// <summary>
/// A centre's managers download a copy of their own centre's data and nothing else; the platform's
/// super admins download a backup of the whole database, which loads into a new database with the
/// same rows.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BackupTests(ApiFixture fixture)
{
    private const string Export = "/api/export";
    private const string Backup = "/api/platform/backup";

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private static async Task<ZipArchive> ZipAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"Got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            return new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        }
    }

    private static string Text(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // ---- The centre's own export ----------------------------------------------------------------

    [Fact]
    public async Task A_manager_downloads_the_centres_own_rows_only()
    {
        // Something the platform keeps about Alnoor that the centre does not see in its trail.
        await using (var db = fixture.CreateDbContext())
        {
            db.AuditEntries.Add(new AuditEntry
            {
                CentreId = fixture.Centres.Alnoor.Id, ActorName = "Platform Admin", ByPlatform = true,
                Action = AuditActions.BillingPaymentAdded, EntityType = "centre_payment", EntityRef = "billing-secret-ref",
            });
            await db.SaveChangesAsync();
        }

        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var zip = await ZipAsync(await manager.PostAsync(Export));

        var names = zip.Entries.Select(e => e.FullName).ToList();
        Assert.Contains("Students.csv", names);
        Assert.Contains("Payments.csv", names);
        Assert.Contains("AttendanceRecords.csv", names);
        Assert.Contains("AuditEntries.csv", names);
        Assert.DoesNotContain("CentreSubscriptions.csv", names);
        Assert.DoesNotContain("CentrePayments.csv", names);
        Assert.DoesNotContain("Users.csv", names);
        Assert.DoesNotContain("DataProtectionKeys.csv", names);

        var all = string.Join("\n", zip.Entries.Select(Text));
        Assert.Contains("Alnoor Student", all);
        Assert.Contains("Alnoor Teacher", all);
        Assert.DoesNotContain("Mostakbal", all);
        Assert.DoesNotContain("billing-secret-ref", all);

        // Every row of every file is Alnoor's: the CentreId column holds its id only.
        foreach (var entry in zip.Entries)
        {
            var lines = Text(entry).TrimStart('\uFEFF').Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            var header = lines[0].Split(',');
            var column = Array.IndexOf(header, "CentreId");
            Assert.True(column >= 0, $"{entry.FullName} has no CentreId column");
            Assert.All(lines.Skip(1), line => Assert.Equal(fixture.Centres.Alnoor.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), line.Split(',')[column]));
        }

        // UTF-8 with a BOM, so Excel shows Arabic.
        using var students = zip.GetEntry("Students.csv")!.Open();
        var bom = new byte[3];
        await students.ReadExactlyAsync(bom);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bom);

        // The download is in the centre's trail.
        await using var check = fixture.CreateDbContext();
        Assert.True(await check.AuditEntries.AnyAsync(e => e.CentreId == fixture.Centres.Alnoor.Id && e.Action == AuditActions.DataExported));
    }

    [Fact]
    public async Task Only_managers_download_the_centre_and_never_on_the_platform_site()
    {
        using (var employee = await SignInAsync("alnoor.test", "01000000002"))
        using (var response = await employee.PostAsync(Export))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using (var anonymous = new BrowserSession(fixture.Factory, "alnoor.test"))
        {
            await anonymous.StartAsync();
            using var response = await anonymous.PostAsync(Export);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        using (var response = await admin.PostAsync(Export))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // A GET (a link or an image on another site) does nothing.
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var get = await manager.GetAsync(Export);
        Assert.NotEqual(HttpStatusCode.OK, get.StatusCode);
    }

    [Fact]
    public async Task Downloads_are_limited_per_hour()
    {
        await using var limited = fixture.Factory.WithWebHostBuilder(web => web.UseSetting("Security:ExportsPerHour", "2"));
        using var manager = new BrowserSession(limited, "mostakbal.test");
        using (var login = await manager.LoginAsync("manager@mostakbal.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        for (var i = 0; i < 2; i++)
        {
            using var allowed = await manager.PostAsync(Export);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var throttled = await manager.PostAsync(Export);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
    }

    [Theory]
    [InlineData("=1+2", "'=1+2")]
    [InlineData("+20100", "'+20100")]
    [InlineData("-x", "'-x")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("أحمد", "أحمد")]
    public void Text_a_spreadsheet_would_run_is_kept_as_text(string value, string expected) =>
        Assert.Equal(expected, CentreExport.Defuse(value));

    [Theory]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("plain", "plain")]
    public void Fields_are_quoted_when_needed(string value, string expected) =>
        Assert.Equal(expected, CentreExport.Field(value));

    // ---- The platform backup --------------------------------------------------------------------

    [Fact]
    public async Task Only_super_admins_take_a_platform_backup()
    {
        using (var operatorSession = await SignInAsync(ApiFixture.PlatformHost, "operator@platform.test"))
        {
            using var response = await operatorSession.PostAsync(Backup);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            // An operator still sees when the last one was taken.
            using var status = await operatorSession.GetAsync(Backup);
            Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        }

        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var onCentre = await manager.PostAsync(Backup);
        Assert.Equal(HttpStatusCode.NotFound, onCentre.StatusCode);
    }

    [Fact]
    public async Task A_backup_lists_every_table_with_its_rows_and_loads_into_a_new_database()
    {
        using var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test");
        var path = Path.Combine(Path.GetTempPath(), $"educore-test-{Guid.NewGuid():N}.zip");
        var target = new SqlConnectionStringBuilder(fixture.ConnectionString) { InitialCatalog = $"EduCore_Restore_{Guid.NewGuid():N}" }.ConnectionString;
        try
        {
            using (var response = await admin.PostAsync(Backup))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                await using var file = File.Create(path);
                await response.Content.CopyToAsync(file);
            }

            BackupManifest manifest;
            await using (var file = File.OpenRead(path))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                manifest = await BackupRestore.ReadManifestAsync(zip);
            }

            await using (var source = fixture.CreateDbContext())
            {
                Assert.Equal((await source.Database.GetAppliedMigrationsAsync()).Last(), manifest.Migration);
                var names = manifest.Tables.Select(t => t.Name).ToList();
                Assert.Contains("Centres", names);
                Assert.Contains("Users", names);
                Assert.Contains("Students", names);
                Assert.Contains("AuditEntries", names);
                Assert.Equal(await source.Centres.CountAsync(), manifest.Tables.Single(t => t.Name == "Centres").Rows);
                Assert.Equal(await source.Users.CountAsync(), manifest.Tables.Single(t => t.Name == "Users").Rows);
                Assert.Equal(await source.Students.IgnoreQueryFilters().CountAsync(), manifest.Tables.Single(t => t.Name == "Students").Rows);
            }

            // The backup is recorded, so the platform home knows when it was taken.
            var status = await admin.GetAsync(Backup);
            var backupStatus = await status.Content.ReadFromJsonAsync<BackupStatus>();
            Assert.NotNull(backupStatus?.LastBackupAtUtc);
            Assert.False(backupStatus.Overdue);

            var restored = await BackupRestore.RestoreAsync(path, target, TextWriter.Null);
            Assert.Equal(manifest.Tables.Select(t => (t.Name, t.Rows)), restored);

            await using (var copy = new EduCoreDbContext(new DbContextOptionsBuilder<EduCoreDbContext>().UseSqlServer(target).Options))
            {
                foreach (var table in manifest.Tables)
                {
                    // Table names come from the manifest the test just checked, not from input.
                    var sql = "SELECT COUNT(*) AS [Value] FROM " + BackupTable.Quote(table.Schema) + "." + BackupTable.Quote(table.Name);
                    var count = await copy.Database.SqlQueryRaw<int>(sql).SingleAsync();
                    Assert.True(table.Rows == count, $"{table.Name}: {table.Rows} in the backup, {count} restored");
                }

                var student = await copy.Students.IgnoreQueryFilters().SingleAsync(s => s.Id == fixture.Alnoor.StudentId);
                Assert.Equal("Alnoor Student", student.FullName);
                Assert.Equal(fixture.Centres.Alnoor.Id, student.CentreId);
            }

            // A second restore into a database that now holds data is refused, and changes nothing.
            await Assert.ThrowsAsync<InvalidOperationException>(() => BackupRestore.RestoreAsync(path, target, TextWriter.Null));
        }
        finally
        {
            File.Delete(path);
            await using var copy = new EduCoreDbContext(new DbContextOptionsBuilder<EduCoreDbContext>().UseSqlServer(target).Options);
            await copy.Database.EnsureDeletedAsync();
        }
    }
}
