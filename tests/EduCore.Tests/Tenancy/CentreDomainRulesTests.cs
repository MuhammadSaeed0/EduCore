using EduCore.Domain.Centres;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Tenancy;

/// <summary>Database-level guarantees that keep the host-to-centre mapping unambiguous.</summary>
[Collection(ApiCollection.Name)]
public sealed class CentreDomainRulesTests(ApiFixture fixture)
{
    [Theory]
    [InlineData("alnoor.test", "alnoor.test")]
    [InlineData("  Alnoor.TEST  ", "alnoor.test")]
    [InlineData("alnoor.test.", "alnoor.test")]
    public void Host_names_are_normalised(string input, string expected) =>
        Assert.Equal(expected, CentreDomain.Normalize(input));

    [Fact]
    public async Task A_host_cannot_be_registered_to_two_centres()
    {
        await using var db = fixture.CreateDbContext();
        db.CentreDomains.Add(new CentreDomain { CentreId = fixture.Centres.Mostakbal.Id, HostName = "alnoor.test" });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Duplicate_check_is_case_insensitive_because_hosts_are_stored_lowercase()
    {
        await using var db = fixture.CreateDbContext();
        db.CentreDomains.Add(new CentreDomain { CentreId = fixture.Centres.Mostakbal.Id, HostName = "ALNOOR.TEST" });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_centre_cannot_have_two_primary_domains()
    {
        await using var db = fixture.CreateDbContext();
        db.CentreDomains.Add(new CentreDomain
        {
            CentreId = fixture.Centres.Mostakbal.Id,
            HostName = "second-primary.test",
            IsPrimary = true,
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Lowercase_rule_is_enforced_by_the_database_even_without_the_app()
    {
        await using var db = fixture.CreateDbContext();

        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.Database.ExecuteSqlRawAsync(
                "INSERT INTO CentreDomains (CentreId, HostName, IsPrimary, CreatedAtUtc) VALUES ({0}, 'UPPER.test', 0, SYSUTCDATETIME())",
                fixture.Centres.Mostakbal.Id));
    }
}
