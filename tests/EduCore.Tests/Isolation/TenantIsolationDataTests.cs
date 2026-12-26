using EduCore.Domain.Common;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Persistence;
using EduCore.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Isolation;

/// <summary>
/// The isolation guarantees below the API: the query filter, save-time stamping, the composite
/// foreign keys in the database, and source rules that keep the filter from being bypassed.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TenantIsolationDataTests(ApiFixture fixture)
{
    [Fact]
    public async Task Context_bound_to_a_centre_sees_only_that_centre()
    {
        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);

        Assert.NotEmpty(await db.Students.ToListAsync());
        Assert.All(await db.Students.ToListAsync(), s => Assert.Equal(fixture.Centres.Alnoor.Id, s.CentreId));
        Assert.Null(await db.Students.FirstOrDefaultAsync(s => s.Id == fixture.Mostakbal.StudentId));
        Assert.Null(await db.Groups.FirstOrDefaultAsync(g => g.Id == fixture.Mostakbal.GroupId));
    }

    [Fact]
    public async Task Context_without_a_centre_sees_no_centre_data()
    {
        await using var db = fixture.CreateDbContext();

        Assert.Equal(0, await db.Students.CountAsync());
        Assert.Equal(0, await db.Teachers.CountAsync());
        Assert.Equal(0, await db.Groups.CountAsync());
        Assert.Equal(0, await db.GroupSchedules.CountAsync());
        Assert.Equal(0, await db.Enrollments.CountAsync());
        Assert.Equal(0, await db.Grades.CountAsync());
        Assert.Equal(0, await db.Subjects.CountAsync());

        // The rows do exist: the filter is what hides them.
        Assert.True(await db.Students.IgnoreQueryFilters([EduCoreDbContext.TenantFilter]).AnyAsync());
    }

    [Fact]
    public async Task Context_without_a_centre_cannot_add_centre_data()
    {
        await using var db = fixture.CreateDbContext();
        db.Students.Add(new Student { FullName = "Orphan", GradeId = fixture.Alnoor.GradeId, CentreId = fixture.Centres.Alnoor.Id });

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task New_rows_take_the_bound_centre_whatever_the_entity_says()
    {
        int id;
        await using (var db = fixture.CreateDbContext(fixture.Centres.Alnoor))
        {
            var student = new Student { FullName = "Stamped", GradeId = fixture.Alnoor.GradeId, CentreId = fixture.Centres.Mostakbal.Id };
            db.Students.Add(student);
            await db.SaveChangesAsync();
            id = student.Id;
        }

        await using var check = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Assert.Equal(fixture.Centres.Alnoor.Id, (await check.Students.SingleAsync(s => s.Id == id)).CentreId);
    }

    [Fact]
    public async Task Another_centres_row_attached_by_hand_cannot_be_saved()
    {
        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        var forged = new Student
        {
            Id = fixture.Mostakbal.StudentId,
            CentreId = fixture.Centres.Mostakbal.Id,
            FullName = "Forged",
            GradeId = fixture.Mostakbal.GradeId,
        };
        db.Students.Attach(forged);
        db.Entry(forged).Property(s => s.FullName).IsModified = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());

        db.Entry(forged).State = EntityState.Deleted;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Database_rejects_links_between_centres()
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();

        // An Alnoor group pointing at Mostakbal's teacher, written straight to the database.
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Groups (CentreId, Name, SubjectId, GradeId, TeacherId, MonthlyFeePiasters, IsActive, CreatedAtUtc)
            VALUES (@centre, N'Raw cross-centre group', @subject, @grade, @teacher, 0, 1, SYSUTCDATETIME())
            """;
        command.Parameters.AddWithValue("@centre", fixture.Centres.Alnoor.Id);
        command.Parameters.AddWithValue("@subject", fixture.Alnoor.SubjectId);
        command.Parameters.AddWithValue("@grade", fixture.Alnoor.GradeId);
        command.Parameters.AddWithValue("@teacher", fixture.Mostakbal.TeacherId);

        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(547, error.Number); // foreign key violation

        // An Alnoor enrollment of a Mostakbal student.
        command.CommandText = """
            INSERT INTO Enrollments (CentreId, StudentId, GroupId, EnrolledOn, CreatedAtUtc)
            VALUES (@centre, @student, @group, '2026-09-01', SYSUTCDATETIME())
            """;
        command.Parameters.Clear();
        command.Parameters.AddWithValue("@centre", fixture.Centres.Alnoor.Id);
        command.Parameters.AddWithValue("@student", fixture.Mostakbal.StudentId);
        command.Parameters.AddWithValue("@group", fixture.Alnoor.GroupId);

        error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(547, error.Number);

        // Money and attendance rows of one centre cannot point at another centre's rows either.
        var crossCentreRows = new (string Sql, (string Name, int Value)[] Values)[]
        {
            (
                "INSERT INTO PaymentAllocations (CentreId, PaymentId, ChargeId, AmountPiasters) VALUES (@centre, @own, @other, 100)",
                [("@own", fixture.Alnoor.PaymentId), ("@other", fixture.Mostakbal.ChargeId)]
            ),
            (
                "INSERT INTO MonthlyCharges (CentreId, StudentId, GroupId, Month, AmountPiasters, DiscountPiasters, PaidPiasters, CreatedAtUtc) " +
                "VALUES (@centre, @other, @own, '2020-01-01', 100, 0, 0, SYSUTCDATETIME())",
                [("@own", fixture.Alnoor.GroupId), ("@other", fixture.Mostakbal.StudentId)]
            ),
            (
                "INSERT INTO Payments (CentreId, ReceiptNumber, StudentId, AmountPiasters, PaidOn, RecordedByUserId, RecordedByName, CreatedAtUtc) " +
                "VALUES (@centre, 999999, @other, 100, '2026-09-01', @own, N'x', SYSUTCDATETIME())",
                [("@own", fixture.Users.AlnoorManager.Id), ("@other", fixture.Mostakbal.StudentId)]
            ),
            (
                "INSERT INTO Refunds (CentreId, PaymentId, ChargeId, AmountPiasters, RefundedOn, Method, Reason, RecordedByUserId, RecordedByName, CreatedAtUtc) " +
                "VALUES (@centre, @other, @own, 100, '2026-09-10', 1, N'x', @user, N'x', SYSUTCDATETIME())",
                [("@own", fixture.Alnoor.ChargeId), ("@other", fixture.Mostakbal.PaymentId), ("@user", fixture.Users.AlnoorManager.Id)]
            ),
            (
                "INSERT INTO Refunds (CentreId, PaymentId, ChargeId, AmountPiasters, RefundedOn, Method, Reason, RecordedByUserId, RecordedByName, CreatedAtUtc) " +
                "VALUES (@centre, @own, @other, 100, '2026-09-10', 1, N'x', @user, N'x', SYSUTCDATETIME())",
                [("@own", fixture.Alnoor.PaymentId), ("@other", fixture.Mostakbal.ChargeId), ("@user", fixture.Users.AlnoorManager.Id)]
            ),
            (
                "INSERT INTO AttendanceRecords (CentreId, SessionId, StudentId, Status) VALUES (@centre, @own, @other, 1)",
                [("@own", fixture.Alnoor.SessionId), ("@other", fixture.Mostakbal.StudentId)]
            ),
            (
                "INSERT INTO GroupSessions (CentreId, GroupId, Date, CreatedAtUtc) VALUES (@centre, @other, '2020-01-01', SYSUTCDATETIME())",
                [("@other", fixture.Mostakbal.GroupId)]
            ),
            (
                "INSERT INTO SessionChanges (CentreId, GroupId, Date, Kind, Reason, CreatedByName, CreatedAtUtc) " +
                "VALUES (@centre, @other, '2020-01-01', 1, N'x', N'x', '2020-01-01')",
                [("@other", fixture.Mostakbal.GroupId)]
            ),
            (
                "INSERT INTO WaitingEntries (CentreId, GroupId, StudentId, CreatedByName, CreatedAtUtc) " +
                "VALUES (@centre, @other, @own, N'x', '2020-01-01')",
                [("@other", fixture.Mostakbal.GroupId), ("@own", fixture.Alnoor.StudentId)]
            ),
            (
                "INSERT INTO WaitingEntries (CentreId, GroupId, StudentId, CreatedByName, CreatedAtUtc) " +
                "VALUES (@centre, @own, @other, N'x', '2020-01-01')",
                [("@own", fixture.Alnoor.GroupId), ("@other", fixture.Mostakbal.StudentId)]
            ),
            (
                "INSERT INTO ReportLinks (CentreId, StudentId, Month, TokenHash, CreatedAtUtc, CreatedByName, ExpiresAtUtc) " +
                "VALUES (@centre, @other, '2020-01-01', 0x01, '2020-01-01', N'x', '2020-01-31')",
                [("@other", fixture.Mostakbal.StudentId)]
            ),
            (
                "SET XACT_ABORT ON; BEGIN TRANSACTION; DECLARE @id int; " +
                "INSERT INTO GuardianReminders (CentreId, Month, Phone, AmountPiasters, RecordedByUserId, RecordedByName, CreatedAtUtc) " +
                "VALUES (@centre, '2020-01-01', '201000000000', 100, @own, N'x', SYSUTCDATETIME()); SET @id = SCOPE_IDENTITY(); " +
                "INSERT INTO GuardianReminderStudents (CentreId, ReminderId, StudentId) VALUES (@centre, @id, @other); COMMIT",
                [("@own", fixture.Users.AlnoorManager.Id), ("@other", fixture.Mostakbal.StudentId)]
            ),
        };
        foreach (var (sql, values) in crossCentreRows)
        {
            command.CommandText = sql;
            command.Parameters.Clear();
            command.Parameters.AddWithValue("@centre", fixture.Centres.Alnoor.Id);
            foreach (var (name, value) in values)
            {
                command.Parameters.AddWithValue(name, value);
            }

            error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
            Assert.True(error.Number == 547, $"{sql} failed with {error.Number}: {error.Message}");
        }
    }

    [Fact]
    public async Task Database_refuses_paying_a_charge_beyond_its_net_amount()
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE MonthlyCharges SET PaidPiasters = AmountPiasters - DiscountPiasters + 1 WHERE Id = @id";
        command.Parameters.AddWithValue("@id", fixture.Alnoor.ChargeId);

        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(547, error.Number); // check constraint violation
    }

    /// <summary>
    /// Two payments that read the same charge before either is saved: the second save must fail,
    /// or its paid amount silently overwrites the first one's.
    /// </summary>
    [Fact]
    public async Task Charges_changed_by_someone_else_since_they_were_read_cannot_be_saved()
    {
        await using var first = fixture.CreateDbContext(fixture.Centres.Alnoor);
        await using var second = fixture.CreateDbContext(fixture.Centres.Alnoor);
        var firstCopy = await first.MonthlyCharges.SingleAsync(c => c.Id == fixture.Alnoor.ChargeId);
        var secondCopy = await second.MonthlyCharges.SingleAsync(c => c.Id == fixture.Alnoor.ChargeId);
        try
        {
            firstCopy.PaidPiasters += 100;
            await first.SaveChangesAsync();

            secondCopy.PaidPiasters += 100;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        }
        finally
        {
            await using var restore = fixture.CreateDbContext(fixture.Centres.Alnoor);
            var charge = await restore.MonthlyCharges.SingleAsync(c => c.Id == fixture.Alnoor.ChargeId);
            charge.PaidPiasters = CentreData.PaidPiasters;
            await restore.SaveChangesAsync();
        }
    }

    [Fact]
    public void Every_centre_owned_entity_has_the_named_tenant_filter()
    {
        using var db = fixture.CreateDbContext();
        var tenantTypes = typeof(ITenantEntity).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ITenantEntity).IsAssignableFrom(t))
            .ToList();

        Assert.NotEmpty(tenantTypes);
        foreach (var type in tenantTypes)
        {
            var entityType = db.Model.FindEntityType(type);
            Assert.True(entityType is not null, $"{type.Name} is not mapped.");
            Assert.Contains(entityType.GetDeclaredQueryFilters(), f => f.Key == EduCoreDbContext.TenantFilter);
        }
    }

    /// <summary>
    /// These calls skip the tenant filter (or EF entirely). Any use in application code must be
    /// reviewed and listed here with the reason.
    /// </summary>
    private static readonly string[] FilterBypasses =
        ["IgnoreQueryFilters", "ExecuteSql", "FromSql", "SqlQuery"];

    private static readonly HashSet<string> AllowedBypassFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        // The platform's list of centres: counts per centre (never rows) of what each limit
        // counts, for platform admins on the platform host, where no centre is resolved. It sets
        // aside the tenant filter only, by name. CentreUsageTests checks the figures do not mix.
        "EduCore.Infrastructure/Platform/PlatformCentreService.Usage.cs",
    };

    [Fact]
    public void Application_code_does_not_bypass_the_tenant_filter()
    {
        var src = Path.Combine(RepositoryRoot(), "src");
        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => !AllowedBypassFiles.Contains(Path.GetRelativePath(src, f).Replace('\\', '/')))
            .SelectMany(f => FilterBypasses
                .Where(token => File.ReadAllText(f).Contains(token, StringComparison.Ordinal))
                .Select(token => $"{Path.GetRelativePath(src, f)}: {token}"))
            .ToList();

        Assert.Empty(offenders);
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EduCore.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root (EduCore.slnx) not found.");
    }
}
