using EduCore.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
    app.UseHttpsRedirection();
}

// The Angular client is built into wwwroot and served by this same application.
app.UseDefaultFiles();
app.UseStaticFiles();

app.UseAuthorization();

app.MapControllers();

// Unknown API routes return 404 instead of falling through to the Angular shell.
app.MapFallback("/api/{*path}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

await app.RunAsync();
