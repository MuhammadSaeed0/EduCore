using System.Net;
using System.Net.Http.Json;
using EduCore.Api.Security;
using EduCore.Infrastructure;
using EduCore.Infrastructure.Persistence;
using EduCore.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Deployment;

/// <summary>What a real installation relies on: hardening headers, and a new database set up from configuration alone.</summary>
[Collection(ApiCollection.Name)]
public sealed class DeploymentTests(ApiFixture fixture)
{
    [Theory]
    [InlineData("alnoor.test", "/api/health", HttpStatusCode.OK)]
    [InlineData("alnoor.test", "/api/no-such-route", HttpStatusCode.NotFound)]
    [InlineData("alnoor.test", "/api/students", HttpStatusCode.Unauthorized)]
    [InlineData("unknown.example", "/", HttpStatusCode.NotFound)]
    [InlineData(ApiFixture.PlatformHost, "/api/auth/session", HttpStatusCode.OK)]
    public async Task Every_response_carries_the_hardening_headers(string host, string path, HttpStatusCode status)
    {
        using var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.GetAsync(path);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, Header(response, "Content-Security-Policy"));
        Assert.Contains("frame-ancestors 'none'", SecurityHeadersMiddleware.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.Contains("script-src 'self';", SecurityHeadersMiddleware.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("strict-origin-when-cross-origin", Header(response, "Referrer-Policy"));
        Assert.Equal("same-origin", Header(response, "Cross-Origin-Opener-Policy"));
        Assert.StartsWith("max-age=", Header(response, "Strict-Transport-Security"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_reports_the_running_build()
    {
        using var browser = new BrowserSession(fixture.Factory, "alnoor.test");
        using var response = await browser.GetAsync("/api/health");
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("ok", body.GetProperty("status").GetString());
        var version = body.GetProperty("version").GetString();
        Assert.False(string.IsNullOrWhiteSpace(version));
    }

    [Fact]
    public async Task A_new_installation_migrates_itself_and_creates_the_first_platform_admin_once()
    {
        var connection = new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = $"EduCore_Install_{Guid.NewGuid():N}",
        }.ConnectionString;
        const string adminHost = "admin.install.test";
        const string email = "owner@install.test";
        const string password = "First-admin-pass-1";

        WebApplicationFactory<Program> Install(params (string Key, string Value)[] settings) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
            {
                web.UseEnvironment("Production");
                web.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", connection);
                web.UseSetting("Platform:Hosts:0", adminHost);
                web.UseSetting("Database:MigrateOnStartup", "true");
                foreach (var (key, value) in settings)
                {
                    web.UseSetting(key, value);
                }
            });

        try
        {
            // An empty database whose schema was not applied yet: the bootstrap waits, the site still starts.
            var master = new SqlConnectionStringBuilder(connection) { InitialCatalog = "master" }.ConnectionString;
            await using (var sql = new SqlConnection(master))
            {
                await sql.OpenAsync();
                await using var create = sql.CreateCommand();
                create.CommandText = $"CREATE DATABASE [{new SqlConnectionStringBuilder(connection).InitialCatalog}]";
                await create.ExecuteNonQueryAsync();
            }

            await using (var app = Install(
                ("Database:MigrateOnStartup", "false"),
                ("Bootstrap:PlatformAdmin:Email", email),
                ("Bootstrap:PlatformAdmin:Password", password)))
            {
                using var browser = new BrowserSession(app, adminHost);
                using var health = await browser.GetAsync("/api/health");
                Assert.Equal(HttpStatusCode.OK, health.StatusCode);
            }

            await using (var db = Context(connection))
            {
                Assert.NotEmpty(await db.Database.GetPendingMigrationsAsync());
            }

            // Without bootstrap settings: tables are created, nobody can sign in.
            await using (var app = Install())
            {
                using var browser = new BrowserSession(app, adminHost);
                using var login = await browser.LoginAsync(email, password);
                Assert.NotEqual(HttpStatusCode.OK, login.StatusCode);
            }

            await using (var db = Context(connection))
            {
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
                Assert.Equal(0, await db.Users.CountAsync());
                Assert.Equal(0, await db.Centres.CountAsync());
            }

            await using (var app = Install(
                ("Bootstrap:PlatformAdmin:FullName", "Owner"),
                ("Bootstrap:PlatformAdmin:Email", email),
                ("Bootstrap:PlatformAdmin:Password", password)))
            {
                using var browser = new BrowserSession(app, adminHost);
                using var login = await browser.LoginAsync(email, password);
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
                using var centres = await browser.GetAsync("/api/platform/centres");
                Assert.Equal(HttpStatusCode.OK, centres.StatusCode);
            }

            // Left in place by mistake, the settings change nothing once an admin exists.
            await using (var app = Install(
                ("Bootstrap:PlatformAdmin:Email", "intruder@install.test"),
                ("Bootstrap:PlatformAdmin:Password", "Another-pass-1")))
            {
                using var browser = new BrowserSession(app, adminHost);
                using var login = await browser.LoginAsync("intruder@install.test", "Another-pass-1");
                Assert.NotEqual(HttpStatusCode.OK, login.StatusCode);
            }

            await using (var db = Context(connection))
            {
                var admin = Assert.Single(await db.Users.ToListAsync());
                Assert.Null(admin.CentreId);
                Assert.Equal(("Owner", email), (admin.FullName, admin.Email));
            }
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await using var db = Context(connection);
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values)
            ? string.Join(",", values)
            : "";

    private static EduCoreDbContext Context(string connection) =>
        new(new DbContextOptionsBuilder<EduCoreDbContext>().UseSqlServer(connection).Options);
}
