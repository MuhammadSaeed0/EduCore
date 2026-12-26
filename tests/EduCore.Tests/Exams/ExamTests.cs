using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Exams;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Exams;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Exams;

/// <summary>
/// Exams (full plan, managers and employees): an exam per group and day, a mark or an absence
/// per student who was in the group that day, and each student's results. Each test creates its
/// own centre, so the shared centres keep the feature off.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ExamTests(ApiFixture fixture)
{
    private const string Day = "2026-09-25";

    private sealed record Centre(int Id, BrowserSession Manager);

    /// <summary>
    /// Group A with "Exam Student" (from the usual data), "Amr Member" (joined 1 September),
    /// "Mona Left" (left 30 September) and "Zed Late" (joined 1 October); and an archived group.
    /// </summary>
    private sealed record Data(int GroupA, int Archived, int Student, int Amr, int Mona, int Zed);

    private async Task<Centre> CentreAsync(int planId = Plan.FullId, bool exams = true)
    {
        using var admin = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using (var login = await admin.LoginAsync("admin@platform.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var slug = "e" + Guid.NewGuid().ToString("N")[..12];
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId }),
            HttpStatusCode.Created);
        var email = $"manager@{slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{detail.Id}/managers", new { fullName = "Exam Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);

        await fixture.KeepPasswordsAsync(slug + ".test");
        var manager = new BrowserSession(fixture.Factory, slug + ".test");
        using (var login = await manager.LoginAsync(email, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        if (exams)
        {
            await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/exams", new { enabled = true }));
        }

        return new Centre(detail.Id, manager);
    }

    private async Task<Data> SeedAsync(Centre centre)
    {
        EduCore.Domain.Centres.Centre entity;
        EduCore.Infrastructure.Identity.ApplicationUser recorder;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centre.Id);
            recorder = await db.Users.SingleAsync(u => u.CentreId == centre.Id);
        }

        var seeded = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Exam", recorder);
        await using (var db = fixture.CreateDbContext(entity))
        {
            var groupA = await db.Groups.SingleAsync(g => g.Id == seeded.GroupId);
            Student New(string name) => new() { FullName = name, GradeId = groupA.GradeId, JoinedOn = new DateOnly(2026, 9, 1) };
            var amr = New("Amr Member");
            var mona = New("Mona Left");
            var zed = New("Zed Late");
            var archived = new Group
            {
                Name = "Old Group",
                SubjectId = groupA.SubjectId,
                GradeId = groupA.GradeId,
                TeacherId = seeded.TeacherId,
                MonthlyFeePiasters = 10000,
                IsActive = false,
            };
            db.AddRange(amr, mona, zed, archived,
                new Enrollment { Student = amr, GroupId = groupA.Id, EnrolledOn = new DateOnly(2026, 9, 1) },
                new Enrollment { Student = mona, GroupId = groupA.Id, EnrolledOn = new DateOnly(2026, 9, 1), LeftOn = new DateOnly(2026, 9, 30) },
                new Enrollment { Student = zed, GroupId = groupA.Id, EnrolledOn = new DateOnly(2026, 10, 1) });
            await db.SaveChangesAsync();
            return new Data(groupA.Id, archived.Id, seeded.StudentId, amr.Id, mona.Id, zed.Id);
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

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (body.Length == 0)
            {
                return null;
            }

            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
        }
    }

    private static Task<HttpResponseMessage> CreateAsync(BrowserSession session, int? groupId, string? title = "Unit 1", string? heldOn = Day, decimal? maxScore = 20) =>
        session.PostAsync("/api/exams", new { groupId, title, heldOn, maxScore });

    private static Task<HttpResponseMessage> MarkAsync(BrowserSession session, int examId, params object[] results) =>
        session.SendAsync(HttpMethod.Put, $"/api/exams/{examId}/results", new { results });

    private static string Today => FromToday(0);

    private static string FromToday(int days) =>
        new EduCore.Infrastructure.Common.CentreClock(TimeProvider.System).Today.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Students_in_the_group_on_the_day_get_a_mark_or_an_absence()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);

        var exam = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA, title: "  Unit 1  ", maxScore: 20), HttpStatusCode.Created);
        Assert.Equal(("Unit 1", "Exam Group", new DateOnly(2026, 9, 25), 20m), (exam.Title, exam.GroupName, exam.HeldOn, exam.MaxScore));
        // Mona left after the exam; Zed joined after it.
        Assert.Equal([data.Amr, data.Student, data.Mona], exam.Students.Select(s => s.StudentId));
        Assert.All(exam.Students, s => Assert.Equal((null, false), (s.Score, s.IsAbsent)));

        var marked = await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id,
            new { studentId = data.Amr, score = 18.5m },
            new { studentId = data.Student, isAbsent = true },
            new { studentId = data.Mona, score = 12 }));
        Assert.Equal(
            [(data.Amr, (decimal?)18.5m, false), (data.Student, null, true), (data.Mona, 12m, false)],
            marked.Students.Select(s => (s.StudentId, s.Score, s.IsAbsent)));

        var list = await ReadAsync<PagedResult<ExamSummary>>(await manager.GetAsync($"/api/exams?groupId={data.GroupA}"));
        var summary = Assert.Single(list.Items);
        Assert.Equal((2, 1, (decimal?)15.25m), (summary.Sat, summary.Absent, summary.Average));

        var results = await ReadAsync<List<StudentExamItem>>(await manager.GetAsync($"/api/students/{data.Amr}/exams"));
        Assert.Equal((exam.Id, "Unit 1", 18.5m, 20m), (results.Single().ExamId, results.Single().Title, results.Single().Score, results.Single().MaxScore));

        // Saving the sheet again replaces it: students left out lose their result.
        marked = await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id, new { studentId = data.Amr, score = 19 }));
        Assert.Equal(
            [(data.Amr, (decimal?)19m, false), (data.Student, null, false), (data.Mona, null, false)],
            marked.Students.Select(s => (s.StudentId, s.Score, s.IsAbsent)));
        Assert.Empty(await ReadAsync<List<StudentExamItem>>(await manager.GetAsync($"/api/students/{data.Mona}/exams")));
        summary = (await ReadAsync<PagedResult<ExamSummary>>(await manager.GetAsync("/api/exams"))).Items.Single();
        Assert.Equal((1, 0, (decimal?)19m), (summary.Sat, summary.Absent, summary.Average));

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=exams"));
        var examRef = exam.Id.ToString(CultureInfo.InvariantCulture);
        Assert.Equal(
            [(AuditActions.ExamResultsSaved, examRef), (AuditActions.ExamResultsSaved, examRef), (AuditActions.ExamCreated, examRef)],
            trail.Items.Select(i => (i.Action, i.EntityRef)));
        using var details = JsonDocument.Parse(trail.Items[1].Details!);
        Assert.Equal((2, 1), (details.RootElement.GetProperty("sat").GetInt32(), details.RootElement.GetProperty("absent").GetInt32()));
        Assert.Equal("Unit 1", details.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Exams_are_listed_newest_first_with_their_group()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        var first = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA, "First", "2026-09-10"), HttpStatusCode.Created);
        var second = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA, "Second", "2026-10-10"), HttpStatusCode.Created);

        var list = await ReadAsync<PagedResult<ExamSummary>>(await manager.GetAsync("/api/exams"));
        Assert.Equal([second.Id, first.Id], list.Items.Select(e => e.Id));
        Assert.All(list.Items, e => Assert.Equal(("Exam Group", 0, 0, (decimal?)null), (e.GroupName, e.Sat, e.Absent, e.Average)));
        Assert.Empty((await ReadAsync<PagedResult<ExamSummary>>(await manager.GetAsync($"/api/exams?groupId={data.Archived}"))).Items);

        // A student's results are newest first too, whatever order they were entered in.
        await ReadAsync<ExamSheet>(await MarkAsync(manager, first.Id, new { studentId = data.Amr, score = 5 }));
        await ReadAsync<ExamSheet>(await MarkAsync(manager, second.Id, new { studentId = data.Amr, isAbsent = true }));
        var results = await ReadAsync<List<StudentExamItem>>(await manager.GetAsync($"/api/students/{data.Amr}/exams"));
        Assert.Equal([(second.Id, (decimal?)null, true), (first.Id, 5m, false)], results.Select(r => (r.ExamId, r.Score, r.IsAbsent)));
    }

    [Theory]
    [InlineData("title", "", Day, 20.0, "required")]
    [InlineData("heldOn", "x", null, 20.0, "required")]
    [InlineData("heldOn", "x", "2019-12-31", 20.0, "out_of_range")]
    [InlineData("maxScore", "x", Day, null, "required")]
    [InlineData("maxScore", "x", Day, 0.0, "out_of_range")]
    [InlineData("maxScore", "x", Day, 1000.5, "out_of_range")]
    [InlineData("maxScore", "x", Day, 10.555, "out_of_range")]
    public async Task Invalid_exams_are_refused(string field, string? title, string? heldOn, double? maxScore, string code)
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        Assert.Equal([code], await ErrorsAsync(await CreateAsync(manager, data.GroupA, title, heldOn, (decimal?)maxScore), field));
    }

    [Fact]
    public async Task An_exam_needs_an_active_group_of_the_centre_and_a_day_within_a_year()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);

        Assert.Equal(["required"], await ErrorsAsync(await CreateAsync(manager, null), "groupId"));
        Assert.Equal(["not_found"], await ErrorsAsync(await CreateAsync(manager, 999_999), "groupId"));
        Assert.Equal(["archived"], await ErrorsAsync(await CreateAsync(manager, data.Archived), "groupId"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await CreateAsync(manager, data.GroupA, heldOn: FromToday(370)), "heldOn"));
        // Set up ahead: allowed, but marks wait until the day.
        var ahead = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA, heldOn: FromToday(7)), HttpStatusCode.Created);
        Assert.Equal(["in_future"], await ErrorsAsync(await MarkAsync(manager, ahead.Id, new { studentId = data.Amr, score = 1 }), "heldOn"));
        var today = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA, heldOn: Today), HttpStatusCode.Created);
        await ReadAsync<ExamSheet>(await MarkAsync(manager, today.Id, new { studentId = data.Amr, score = 1 }));
    }

    [Fact]
    public async Task Invalid_marks_are_refused()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        var exam = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA, maxScore: 20), HttpStatusCode.Created);

        foreach (var (row, code) in new (object Row, string Code)[]
        {
            (new { studentId = data.Amr, score = 20.5m }, "out_of_range"),
            (new { studentId = data.Amr, score = -1 }, "out_of_range"),
            (new { studentId = data.Amr, score = 10.125m }, "out_of_range"),
            (new { studentId = data.Amr, score = 5, isAbsent = true }, "out_of_range"),
            (new { studentId = data.Amr }, "out_of_range"),
            (new { studentId = data.Zed, score = 5 }, "not_enrolled"),
            (new { studentId = 999_999, score = 5 }, "not_enrolled"),
        })
        {
            Assert.Equal([code], await ErrorsAsync(await MarkAsync(manager, exam.Id, row), "results"));
        }

        Assert.Equal(["duplicated"], await ErrorsAsync(
            await MarkAsync(manager, exam.Id, new { studentId = data.Amr, score = 1 }, new { studentId = data.Amr, score = 2 }), "results"));
        var full = await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id, new { studentId = data.Amr, score = 20 }, new { studentId = data.Mona, score = 0 }));
        Assert.Equal([20m, null, 0m], full.Students.Select(s => s.Score));
    }

    [Fact]
    public async Task Changing_an_exam_keeps_its_group_and_its_marks_valid()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        var exam = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA, maxScore: 20), HttpStatusCode.Created);
        await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id, new { studentId = data.Mona, score = 15 }));

        Task<HttpResponseMessage> Update(object body) => manager.SendAsync(HttpMethod.Put, $"/api/exams/{exam.Id}", body);
        Assert.Equal(["below_scores"], await ErrorsAsync(await Update(new { title = "x", heldOn = Day, maxScore = 10 }), "maxScore"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await Update(new { groupId = data.Archived, title = "x", heldOn = Day, maxScore = 20 }), "groupId"));
        Assert.Equal(["in_future"], await ErrorsAsync(await Update(new { title = "x", heldOn = FromToday(3), maxScore = 20 }), "heldOn"));

        // Moved to a day Mona was gone: her mark stays on the sheet; Zed is now in the group.
        var moved = await ReadAsync<ExamSheet>(await Update(new { groupId = data.GroupA, title = "Unit 1 (retake)", heldOn = "2026-10-05", maxScore = 15 }));
        Assert.Equal(("Unit 1 (retake)", new DateOnly(2026, 10, 5), 15m), (moved.Title, moved.HeldOn, moved.MaxScore));
        Assert.Equal([data.Amr, data.Student, data.Mona, data.Zed], moved.Students.Select(s => s.StudentId));
        Assert.Equal(15m, moved.Students.Single(s => s.StudentId == data.Mona).Score);
        // Mona can still be re-marked, as she already has a result.
        await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id, new { studentId = data.Mona, score = 14 }, new { studentId = data.Zed, score = 9 }));

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=exams"));
        Assert.Contains(trail.Items, i => i.Action == AuditActions.ExamUpdated);
    }

    [Fact]
    public async Task A_manager_deletes_an_exam_with_its_results()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        var exam = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA), HttpStatusCode.Created);
        await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id, new { studentId = data.Amr, score = 15 }));

        using (var deleted = await manager.SendAsync(HttpMethod.Delete, $"/api/exams/{exam.Id}", null))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using (var gone = await manager.GetAsync($"/api/exams/{exam.Id}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }

        Assert.Empty(await ReadAsync<List<StudentExamItem>>(await manager.GetAsync($"/api/students/{data.Amr}/exams")));
        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=exams"));
        Assert.Equal(AuditActions.ExamDeleted, trail.Items[0].Action);
        using var details = JsonDocument.Parse(trail.Items[0].Details!);
        Assert.Equal(1, details.RootElement.GetProperty("results").GetInt32());
    }

    [Fact]
    public async Task Exams_need_the_feature_and_the_full_plan()
    {
        var off = await CentreAsync(exams: false);
        using (var manager = off.Manager)
        {
            foreach (var response in new[]
            {
                await manager.GetAsync("/api/exams"),
                await manager.GetAsync("/api/exams/1"),
                await CreateAsync(manager, 1),
                await MarkAsync(manager, 1),
                await manager.GetAsync("/api/students/1/exams"),
            })
            {
                Assert.Equal("feature_disabled", await ProblemCodeAsync(response));
            }
        }

        var basic = await CentreAsync(Plan.BasicId, exams: false);
        using (var manager = basic.Manager)
        {
            Assert.Equal(["not_in_plan"], await ErrorsAsync(
                await manager.SendAsync(HttpMethod.Put, "/api/features/exams", new { enabled = true }), "key", HttpStatusCode.Conflict));
        }
    }

    [Fact]
    public async Task Employees_set_exams_and_marks_but_only_managers_delete()
    {
        using var manager = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await manager.LoginAsync("manager@alnoor.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/exams", new { enabled = true }));
        int? examId = null;
        try
        {
            using var employee = new BrowserSession(fixture.Factory, "alnoor.test");
            using (var login = await employee.LoginAsync("01000000002", TestUsers.Password))
            {
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            }

            var exam = await ReadAsync<ExamSheet>(await CreateAsync(employee, fixture.Alnoor.GroupId), HttpStatusCode.Created);
            examId = exam.Id;
            await ReadAsync<ExamSheet>(await MarkAsync(employee, exam.Id, new { studentId = fixture.Alnoor.StudentId, score = 17 }));
            Assert.Equal(17m, (await ReadAsync<List<StudentExamItem>>(await employee.GetAsync($"/api/students/{fixture.Alnoor.StudentId}/exams"))).Single().Score);

            using var refused = await employee.SendAsync(HttpMethod.Delete, $"/api/exams/{exam.Id}", null);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            await ReadAsync<ExamSheet>(await employee.GetAsync($"/api/exams/{exam.Id}"));
        }
        finally
        {
            if (examId is { } id)
            {
                using var deleted = await manager.SendAsync(HttpMethod.Delete, $"/api/exams/{id}", null);
                Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            }

            await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/exams", new { enabled = false }));
        }
    }

    [Fact]
    public async Task A_centre_never_touches_another_centres_exams_groups_or_students()
    {
        var first = await CentreAsync();
        var second = await CentreAsync();
        using var a = first.Manager;
        using var b = second.Manager;
        var data = await SeedAsync(first);
        var exam = await ReadAsync<ExamSheet>(await CreateAsync(a, data.GroupA), HttpStatusCode.Created);
        await ReadAsync<ExamSheet>(await MarkAsync(a, exam.Id, new { studentId = data.Amr, score = 15 }));

        Assert.Empty((await ReadAsync<PagedResult<ExamSummary>>(await b.GetAsync("/api/exams"))).Items);
        Assert.Equal(["not_found"], await ErrorsAsync(await CreateAsync(b, data.GroupA), "groupId"));
        foreach (var response in new[]
        {
            await b.GetAsync($"/api/exams/{exam.Id}"),
            await b.SendAsync(HttpMethod.Put, $"/api/exams/{exam.Id}", new { title = "x", heldOn = Day, maxScore = 20 }),
            await MarkAsync(b, exam.Id, new { studentId = data.Amr, score = 1 }),
            await b.SendAsync(HttpMethod.Delete, $"/api/exams/{exam.Id}", null),
            await b.GetAsync($"/api/students/{data.Amr}/exams"),
        })
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        var sheet = await ReadAsync<ExamSheet>(await a.GetAsync($"/api/exams/{exam.Id}"));
        Assert.Equal(("Unit 1", 15m), (sheet.Title, sheet.Students.Single(s => s.StudentId == data.Amr).Score));
    }

    // ---- Saving at the same moment ------------------------------------------------------------------
    // The hook stages what a second request saves in between this request's read and its save.

    private async Task<EduCore.Domain.Centres.Centre> EntityAsync(Centre centre)
    {
        await using var db = fixture.CreateDbContext();
        return await db.Centres.SingleAsync(c => c.Id == centre.Id);
    }

    private static bool Saving(DbContext context, EntityState state) =>
        context.ChangeTracker.Entries<ExamResult>().Any(e => e.State == state);

    [Fact]
    public async Task A_sheet_saved_at_the_same_moment_is_saved_on_top_of_the_other()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        var entity = await EntityAsync(centre);
        var exam = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA), HttpStatusCode.Created);

        // The other save marks Amr first.
        fixture.SaveHook.Arm(context => Saving(context, EntityState.Added), async () =>
        {
            await using var other = fixture.CreateDbContext(entity);
            other.ExamResults.Add(new ExamResult { ExamId = exam.Id, StudentId = data.Amr, Score = 5 });
            await other.SaveChangesAsync();
        });
        try
        {
            var sheet = await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id,
                new { studentId = data.Amr, score = 18 }, new { studentId = data.Student, isAbsent = true }));
            Assert.Equal(1, fixture.SaveHook.Runs);
            Assert.Equal((18m, true), (sheet.Students.Single(s => s.StudentId == data.Amr).Score, sheet.Students.Single(s => s.StudentId == data.Student).IsAbsent));
        }
        finally
        {
            fixture.SaveHook.Disarm();
        }

        // The failed attempt left no audit entry behind.
        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=exams"));
        Assert.Equal([AuditActions.ExamResultsSaved, AuditActions.ExamCreated], trail.Items.Select(i => i.Action));
    }

    [Fact]
    public async Task A_result_removed_at_the_same_moment_is_saved_again()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        var entity = await EntityAsync(centre);
        var exam = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA), HttpStatusCode.Created);
        await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id, new { studentId = data.Amr, score = 10 }));

        fixture.SaveHook.Arm(context => Saving(context, EntityState.Modified), async () =>
        {
            await using var other = fixture.CreateDbContext(entity);
            await other.ExamResults.Where(r => r.ExamId == exam.Id).ExecuteDeleteAsync();
        });
        try
        {
            var sheet = await ReadAsync<ExamSheet>(await MarkAsync(manager, exam.Id, new { studentId = data.Amr, score = 12 }));
            Assert.Equal(1, fixture.SaveHook.Runs);
            Assert.Equal(12m, sheet.Students.Single(s => s.StudentId == data.Amr).Score);
        }
        finally
        {
            fixture.SaveHook.Disarm();
        }
    }

    [Fact]
    public async Task A_sheet_that_keeps_changing_underneath_answers_busy()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        var entity = await EntityAsync(centre);
        var exam = await ReadAsync<ExamSheet>(await CreateAsync(manager, data.GroupA), HttpStatusCode.Created);

        // Every attempt loses: Amr's result appears when it is being added and disappears when it is being changed.
        fixture.SaveHook.Arm(context => Saving(context, EntityState.Added) || Saving(context, EntityState.Modified), async () =>
        {
            await using var other = fixture.CreateDbContext(entity);
            if (await other.ExamResults.Where(r => r.ExamId == exam.Id).ExecuteDeleteAsync() == 0)
            {
                other.ExamResults.Add(new ExamResult { ExamId = exam.Id, StudentId = data.Amr, Score = 5 });
                await other.SaveChangesAsync();
            }
        }, times: 10);
        try
        {
            Assert.Contains("busy", await ErrorsAsync(
                await MarkAsync(manager, exam.Id, new { studentId = data.Amr, score = 18 }), "results", HttpStatusCode.Conflict));
            Assert.Equal(3, fixture.SaveHook.Runs);
        }
        finally
        {
            fixture.SaveHook.Disarm();
        }
    }
}
