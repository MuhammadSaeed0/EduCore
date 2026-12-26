using EduCore.Api.Auth;
using EduCore.Api.Backups;
using EduCore.Api.Branding;
using EduCore.Api.Development;
using EduCore.Api.Platform;
using EduCore.Api.Reports;
using EduCore.Api.Security;
using EduCore.Api.Tenancy;
using EduCore.Infrastructure;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// A shell command, not a web request: loads a platform backup into a new database (see the README).
if (args.Length > 0 && args[0] == RestoreCommand.Name)
{
    return await RestoreCommand.RunAsync(args, builder.Configuration);
}

builder.Services.AddControllers(options => options.AddAntiforgeryValidation());
builder.Services.AddProblemDetails();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddEduCoreAuth(builder.Configuration, builder.Environment);

var app = builder.Build();

app.UseMiddleware<SecurityHeadersMiddleware>();

if (app.Environment.IsDevelopment())
{
    await DevelopmentSeeder.SeedAsync(app.Services, app.Logger);
}
else
{
    // Opt-in for hosts without a shell (see README, Deployment): applies pending migrations.
    if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<EduCoreDbContext>().Database.MigrateAsync();
    }

    app.UseExceptionHandler();
    app.UseHsts();
    app.UseHttpsRedirection();
}

await PlatformAdminBootstrap.RunAsync(app.Services, app.Configuration, app.Logger);

// Runs before static files, so an unknown host gets nothing: no shell, no API.
app.UseMiddleware<TenantResolutionMiddleware>();

// The Angular client is built into wwwroot and served by this same application.
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();
app.UseAuthentication();
// A sign-in cookie only counts on the centre (or platform host) it was issued for.
app.UseMiddleware<SignedInUserGuardMiddleware>();
// Someone with a password given by someone else chooses their own before anything else.
app.UseMiddleware<MustChangePasswordMiddleware>();
// A view-only platform account changes nothing, on any endpoint.
app.UseMiddleware<ReadOnlyAccountMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();
// The guardian's read-only report link.
app.MapSharedReportPage();
// The site's manifest and icons, for installing it on a phone.
app.MapInstallableApp();

// Unknown API routes return 404 instead of falling through to the Angular shell.
app.MapFallback("/api/{*path}", () => Results.NotFound()).AllowAnonymous();
// The shell itself is public; the data behind it is not.
app.MapFallbackToFile("index.html").AllowAnonymous();

await app.RunAsync();
return 0;

/// <summary>Entry point marker for integration tests (WebApplicationFactory).</summary>
public partial class Program;
