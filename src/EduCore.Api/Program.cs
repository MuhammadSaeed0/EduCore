using EduCore.Api.Auth;
using EduCore.Api.Development;
using EduCore.Api.Tenancy;
using EduCore.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers(options => options.AddAntiforgeryValidation());
builder.Services.AddProblemDetails();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddEduCoreAuth(builder.Configuration, builder.Environment);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    await DevelopmentSeeder.SeedAsync(app.Services, app.Logger);
}
else
{
    app.UseExceptionHandler();
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Runs before static files, so an unknown host gets nothing: no shell, no API.
app.UseMiddleware<TenantResolutionMiddleware>();

// The Angular client is built into wwwroot and served by this same application.
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();
app.UseAuthentication();
// A sign-in cookie only counts on the centre (or platform host) it was issued for.
app.UseMiddleware<SignedInUserGuardMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();

app.MapControllers();

// Unknown API routes return 404 instead of falling through to the Angular shell.
app.MapFallback("/api/{*path}", () => Results.NotFound()).AllowAnonymous();
// The shell itself is public; the data behind it is not.
app.MapFallbackToFile("index.html").AllowAnonymous();

await app.RunAsync();

/// <summary>Entry point marker for integration tests (WebApplicationFactory).</summary>
public partial class Program;
