using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Attendance;
using EduCore.Domain.Billing;
using EduCore.Domain.Exams;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Students;

/// <summary>
/// The guardian's monthly report: only the month's sessions, exams and charges, earlier months
/// as arrears, sections left out when their feature is off, one centre only. Each test creates
/// its own centre, so feature changes stay there.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StudentReportTests(ApiFixture fixture)
{
    private sealed record Centre(int Id, BrowserSession Manager);

    private sealed record Data(int Student, int GroupA, int GroupB);

    private async Task<Centre> CentreAsync()
    {
        using var admin = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using (var login = await admin.LoginAsync("admin@platform.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var slug = "r" + Guid.NewGuid().ToString("N")[..12];
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId = Plan.FullId }),
            HttpStatusCode.Created);
        var email = $"manager@{slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{detail.Id}/managers", new { fullName = "Report Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);

        await fixture.KeepPasswordsAsync(slug + ".test");
        var manager = new BrowserSession(fixture.Factory, slug + ".test");
        using (var login = await manager.LoginAsync(email, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        return new Centre(detail.Id, manager);
    }

    /// <summary>
    /// The usual data (group A, the student present on 5 September, September charged 250 and 100
    /// paid), plus marks, exams and charges just inside and just outside September 2026, and a
    /// second group with no session yet.
    /// </summary>
    private async Task<Data> SeedAsync(Centre centre)
    {
        EduCore.Domain.Centres.Centre entity;
        EduCore.Infrastructure.Identity.ApplicationUser recorder;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centre.Id);
            recorder = await db.Users.SingleAsync(u => u.CentreId == centre.Id);
        }

        var seeded = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Report", recorder);
        await using (var db = fixture.CreateDbContext(entity))
        {
            var a = await db.Groups.SingleAsync(g => g.Id == seeded.GroupId);
            var b = new Group
            {
                Name = "Report B", SubjectId = a.SubjectId, GradeId = a.GradeId, TeacherId = a.TeacherId, MonthlyFeePiasters = 15000,
            };
            var classmate = new Student { FullName = "Report Classmate", GradeId = a.GradeId, JoinedOn = new DateOnly(2026, 9, 1) };
            var absentee = new Student { FullName = "Report Absentee", GradeId = a.GradeId, JoinedOn = new DateOnly(2026, 9, 1) };

            GroupSession Session(Group group, DateOnly date, AttendanceStatus status) => new()
            {
                Group = group, Date = date, Records = [new AttendanceRecord { StudentId = seeded.StudentId, Status = status }],
            };

            Exam Exam(string title, DateOnly heldOn, params ExamResult[] results) => new()
            {
                Group = a, Title = title, HeldOn = heldOn, MaxScore = 20, Results = [.. results],
            };

            db.AddRange(b, classmate, absentee,
                new Enrollment { StudentId = seeded.StudentId, Group = b, EnrolledOn = new DateOnly(2026, 9, 10) },
                new Enrollment { Student = classmate, Group = a, EnrolledOn = new DateOnly(2026, 9, 1) },
                new Enrollment { Student = absentee, Group = a, EnrolledOn = new DateOnly(2026, 9, 1) },
                Session(a, new DateOnly(2026, 8, 31), AttendanceStatus.Absent),
                Session(a, new DateOnly(2026, 9, 1), AttendanceStatus.Absent),
                Session(a, new DateOnly(2026, 9, 12), AttendanceStatus.Absent),
                Session(a, new DateOnly(2026, 9, 19), AttendanceStatus.Excused),
                Session(a, new DateOnly(2026, 9, 30), AttendanceStatus.Present),
                Session(a, new DateOnly(2026, 10, 1), AttendanceStatus.Absent),
                Exam("Before", new DateOnly(2026, 8, 31), new ExamResult { StudentId = seeded.StudentId, Score = 1 }),
                Exam("Unit 1", new DateOnly(2026, 9, 1),
                    new ExamResult { StudentId = seeded.StudentId, Score = 15 },
                    new ExamResult { Student = classmate, Score = 18.5m },
                    new ExamResult { Student = absentee, IsAbsent = true }),
                Exam("Unit 2", new DateOnly(2026, 9, 30), new ExamResult { StudentId = seeded.StudentId, IsAbsent = true }),
                Exam("Classmate only", new DateOnly(2026, 9, 20), new ExamResult { Student = classmate, Score = 10 }),
                Exam("After", new DateOnly(2026, 10, 1), new ExamResult { StudentId = seeded.StudentId, Score = 2 }),
                new MonthlyCharge { StudentId = seeded.StudentId, Group = a, Month = new DateOnly(2026, 8, 1), AmountPiasters = 25000, PaidPiasters = 5000 },
                new MonthlyCharge { StudentId = seeded.StudentId, Group = a, Month = new DateOnly(2026, 7, 1), AmountPiasters = 25000, DiscountPiasters = 25000 },
                new MonthlyCharge { StudentId = seeded.StudentId, Group = b, Month = new DateOnly(2026, 9, 1), AmountPiasters = 15000, DiscountPiasters = 5000 },
                new MonthlyCharge { StudentId = seeded.StudentId, Group = a, Month = new DateOnly(2026, 10, 1), AmountPiasters = 25000 },
                new MonthlyCharge { Student = classmate, Group = a, Month = new DateOnly(2026, 9, 1), AmountPiasters = 25000 });
            await db.SaveChangesAsync();
            return new Data(seeded.StudentId, a.Id, b.Id);
        }
    }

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

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"Expected 400, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static Task<HttpResponseMessage> ReportAsync(BrowserSession session, int student, string? month = "2026-09") =>
        session.GetAsync(month is null ? $"/api/students/{student}/monthly-report" : $"/api/students/{student}/monthly-report?month={month}");

    private static async Task SetFeatureAsync(BrowserSession manager, string key, bool enabled) =>
        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, $"/api/features/{key}", new { enabled }));

    [Fact]
    public async Task The_month_holds_its_own_sessions_exams_and_charges_and_earlier_months_are_arrears()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        await SetFeatureAsync(manager, FeatureKeys.Exams, true);

        var report = await ReadAsync<StudentMonthlyReport>(await ReportAsync(manager, data.Student));
        Assert.Equal(("Report Student", new DateOnly(2026, 9, 1)), (report.FullName, report.Month));
        Assert.False(string.IsNullOrEmpty(report.GradeName));

        // 1 and 30 September count, 31 August and 1 October do not; group B has no session yet.
        Assert.NotNull(report.Attendance);
        Assert.Equal(
            [("Report B", 0, 0, 0), ("Report Group", 2, 2, 1)],
            report.Attendance.Select(a => (a.GroupName, a.Present, a.Absent, a.Excused)));

        // Only the student's own September exams, oldest first; the average leaves the absent out.
        Assert.NotNull(report.Exams);
        Assert.Equal(
            [("Unit 1", (decimal?)15m, false, (decimal?)16.75m), ("Unit 2", null, true, null)],
            report.Exams.Select(e => (e.Title, e.Score, e.IsAbsent, e.Average)));
        Assert.All(report.Exams, e => Assert.Equal(20m, e.MaxScore));

        // September: group A 250 with 100 paid, group B 150 less 50 discount. August's 200 still owed
        // is arrears; July's was discounted away; October's is not counted.
        Assert.NotNull(report.Money);
        Assert.Equal(
            [("Report B", 10000, 0, 10000), ("Report Group", 25000, 10000, 15000)],
            report.Money.Lines.Select(l => (l.GroupName, l.NetPiasters, l.PaidPiasters, l.RemainingPiasters)));
        Assert.Equal((35000, 10000, 25000, 20000),
            (report.Money.DuePiasters, report.Money.PaidPiasters, report.Money.RemainingPiasters, report.Money.ArrearsPiasters));

        // October: the October session and exam, the October charge, and everything before as arrears.
        var october = await ReadAsync<StudentMonthlyReport>(await ReportAsync(manager, data.Student, "2026-10"));
        Assert.Equal([("Report B", 0, 0, 0), ("Report Group", 0, 1, 0)], october.Attendance!.Select(a => (a.GroupName, a.Present, a.Absent, a.Excused)));
        Assert.Equal(["After"], october.Exams!.Select(e => e.Title));
        Assert.Equal((25000, 0, 25000, 45000),
            (october.Money!.DuePiasters, october.Money.PaidPiasters, october.Money.RemainingPiasters, october.Money.ArrearsPiasters));
    }

    [Fact]
    public async Task Sections_whose_feature_is_off_are_left_out()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);

        // Exams are off unless switched on.
        var report = await ReadAsync<StudentMonthlyReport>(await ReportAsync(manager, data.Student));
        Assert.Null(report.Exams);
        Assert.NotNull(report.Attendance);
        Assert.NotNull(report.Money);

        await SetFeatureAsync(manager, FeatureKeys.Billing, false);
        report = await ReadAsync<StudentMonthlyReport>(await ReportAsync(manager, data.Student));
        Assert.Null(report.Money);
        Assert.NotNull(report.Attendance);

        await SetFeatureAsync(manager, FeatureKeys.Attendance, false);
        await SetFeatureAsync(manager, FeatureKeys.Exams, true);
        report = await ReadAsync<StudentMonthlyReport>(await ReportAsync(manager, data.Student));
        Assert.Null(report.Attendance);
        Assert.Null(report.Money);
        Assert.NotNull(report.Exams);
        Assert.Equal("Report Student", report.FullName);
    }

    [Fact]
    public async Task Another_centres_student_is_not_found()
    {
        using var other = new BrowserSession(fixture.Factory, "mostakbal.test");
        using (var login = await other.LoginAsync("manager@mostakbal.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using var response = await ReportAsync(other, fixture.Alnoor.StudentId);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_month_is_a_real_month_up_to_this_one()
    {
        using var employee = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await employee.LoginAsync("01000000002", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var student = fixture.Alnoor.StudentId;
        var today = new EduCore.Infrastructure.Common.CentreClock(TimeProvider.System).Today;
        var report = await ReadAsync<StudentMonthlyReport>(await ReportAsync(employee, student, null));
        Assert.Equal(Months.Start(today), report.Month);

        var next = Months.Format(Months.Start(today).AddMonths(1));
        foreach (var month in new[] { next, "2019-12", "2026-13", "09-2026" })
        {
            Assert.Contains("out_of_range", await ErrorsAsync(await ReportAsync(employee, student, month), "month"));
        }
    }
}
