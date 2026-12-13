using EduCore.Domain.Centres;
using EduCore.Infrastructure;
using EduCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Infrastructure;

/// <summary>
/// Creates a throw-away SQL Server database (migrated with the real migrations), seeds
/// known centres and domains, and hosts the API in memory against it.
/// The server comes from EDUCORE_TEST_SQLSERVER, defaulting to the dedicated LocalDB instance.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private const string DefaultServer = @"Server=(localdb)\EduCore;Trusted_Connection=True;TrustServerCertificate=True";

    private WebApplicationFactory<Program>? _factory;

    public string ConnectionString { get; }

    public TestCentres Centres { get; private set; } = null!;

    public ApiFixture()
    {
        var server = Environment.GetEnvironmentVariable("EDUCORE_TEST_SQLSERVER");
        var builder = new SqlConnectionStringBuilder(string.IsNullOrWhiteSpace(server) ? DefaultServer : server)
        {
            InitialCatalog = $"EduCore_Test_{Guid.NewGuid():N}",
        };
        ConnectionString = builder.ConnectionString;
    }

    public WebApplicationFactory<Program> Factory => _factory
        ?? throw new InvalidOperationException("Fixture not initialised.");

    public EduCoreDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<EduCoreDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        await using (var db = CreateDbContext())
        {
            await db.Database.MigrateAsync();
            Centres = await TestCentres.SeedAsync(db);
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Testing");
            web.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", ConnectionString);
        });
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await using var db = CreateDbContext();
        await db.Database.EnsureDeletedAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Api";
}

/// <summary>Known centres seeded into every test database.</summary>
public sealed record TestCentres(Centre Alnoor, Centre Mostakbal, Centre Suspended)
{
    public static async Task<TestCentres> SeedAsync(EduCoreDbContext db)
    {
        var alnoor = new Centre
        {
            Slug = "alnoor",
            Name = "Alnoor Centre",
            Domains =
            [
                new CentreDomain { HostName = "alnoor.test", IsPrimary = true },
                new CentreDomain { HostName = "alnoor-eg.test" },
                new CentreDomain { HostName = "www.alnoor.test" },
            ],
        };
        var mostakbal = new Centre
        {
            Slug = "mostakbal",
            Name = "Mostakbal Centre",
            Domains = [new CentreDomain { HostName = "mostakbal.test", IsPrimary = true }],
        };
        var suspended = new Centre
        {
            Slug = "suspended",
            Name = "Suspended Centre",
            Status = CentreStatus.Suspended,
            Domains = [new CentreDomain { HostName = "suspended.test", IsPrimary = true }],
        };

        db.Centres.AddRange(alnoor, mostakbal, suspended);
        await db.SaveChangesAsync();
        return new TestCentres(alnoor, mostakbal, suspended);
    }
}
