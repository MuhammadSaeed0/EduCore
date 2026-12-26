using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Attendance;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Academics;

/// <summary>
/// Cancelled and make-up sessions: a cancelled day takes no attendance and pays nothing, a make-up
/// is a one-off session that does, and a teacher is not booked twice without being told.
/// Each test creates its own centre; its group meets today and three days from now at 16:00.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SessionChangeTests(ApiFixture fixture)
{
    private static readonly DateOnly Today = new EduCore.Infrastructure.Common.CentreClock(TimeProvider.System).Today;

    private sealed record Change(
        int Id, int GroupId, string GroupName, DateOnly Date, int Kind, string? Reason, TimeOnly? StartTime, TimeOnly? EndTime, DateOnly? ReplacesDate, string CreatedByName);

    private sealed record Clash(int GroupId, string GroupName, TimeOnly StartTime, TimeOnly EndTime, bool MakeUp);

    private sealed record MakeUpAnswer(Change? Change, List<Clash> Clashes);

    private sealed record Sheet(bool Exists, Change? Cancellation, Change? MakeUp);

    private sealed record Message(string? Phone, string? GuardianName, List<string> Students, string Text);

    private sealed record Line(int GroupId, int Sessions, int CancelledSessions, int MakeUpSessions, int DuePiasters);

    private sealed record Teacher2(List<Line> Lines);

    private sealed record Statement(List<Teacher2> Teachers);

    private sealed record Centre(EduCore.Domain.Centres.Centre Entity, string Host, CentreData Data, BrowserSession Manager, BrowserSession Employee) : IDisposable
    {
        public int Group => Data.GroupId;

        public void Dispose()
        {
            Manager.Dispose();
            Employee.Dispose();
        }
    }

    // ---- Cancelling ----------------------------------------------------------------------------

    [Fact]
    public async Task A_cancelled_session_takes_no_attendance_until_the_cancellation_is_undone()
    {
        using var centre = await CentreAsync();

        var change = await CancelAsync(centre, Today, "  المدرس معتذر ");

        Assert.Equal((centre.Group, "Change Group", Today, 1, "المدرس معتذر"), (change.GroupId, change.GroupName, change.Date, change.Kind, change.Reason));
        var sheet = await SheetAsync(centre, Today);
        Assert.Equal((false, change.Id), (sheet.Exists, sheet.Cancellation!.Id));

        Assert.Equal(["session_cancelled"], await ErrorsAsync(await SaveAsync(centre, Today), "date"));
        Assert.Equal(["session_cancelled"], await ErrorsAsync(await ScanAsync(centre), "groupId"));
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            Assert.False(await db.GroupSessions.AnyAsync(s => s.Date == Today));
        }

        await ReadAsync<Change>(await centre.Manager.SendAsync(HttpMethod.Delete, $"/api/groups/{centre.Group}/session-changes/{change.Id}", null));
        Assert.Null((await SheetAsync(centre, Today)).Cancellation);
        using var saved = await SaveAsync(centre, Today);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
    }

    [Fact]
    public async Task Only_a_scheduled_day_without_attendance_can_be_cancelled()
    {
        using var centre = await CentreAsync();

        Assert.Equal(["not_scheduled"], await ErrorsAsync(await CancelRawAsync(centre, Today.AddDays(1)), "date"));
        Assert.Equal(["required"], await ErrorsAsync(await CancelRawAsync(centre, Today, " "), "reason"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await CancelRawAsync(centre, Today.AddDays(-7 * 14)), "date"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await CancelRawAsync(centre, Today.AddDays(7 * 53)), "date"));

        using (var saved = await SaveAsync(centre, Today))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        Assert.Equal(["has_attendance"], await ErrorsAsync(await CancelRawAsync(centre, Today), "date", HttpStatusCode.Conflict));

        // A sheet with nobody on it is no attendance: it goes, so it is not counted as a session held.
        var lastWeek = Today.AddDays(-7);
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            db.Add(new GroupSession { GroupId = centre.Group, Date = lastWeek });
            await db.SaveChangesAsync();
        }

        await CancelAsync(centre, lastWeek);
        Assert.Equal(["duplicate"], await ErrorsAsync(await CancelRawAsync(centre, lastWeek), "date", HttpStatusCode.Conflict));
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            Assert.False(await db.GroupSessions.AnyAsync(s => s.Date == lastWeek));
        }
    }

    [Fact]
    public async Task A_cancelled_session_does_not_count_as_an_absence_or_break_a_run()
    {
        using var centre = await CentreAsync(new DateOnly(Today.Year, Today.Month, 1).DayOfWeek);
        // Three meetings in one past month: absent, cancelled, absent.
        var month = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-1);
        var first = month;
        while (first.DayOfWeek != new DateOnly(Today.Year, Today.Month, 1).DayOfWeek)
        {
            first = first.AddDays(1);
        }

        await SaveOkAsync(centre, first, AttendanceStatus.Absent);
        await CancelAsync(centre, first.AddDays(7));
        await SaveOkAsync(centre, first.AddDays(14), AttendanceStatus.Absent);

        using var response = await centre.Manager.GetAsync($"/api/reports/absences?month={month:yyyy-MM}&minAbsences=1");
        using var report = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var row = Assert.Single(report.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal((2, 2), (row.GetProperty("absent").GetInt32(), row.GetProperty("longestRun").GetInt32()));
    }

    [Fact]
    public async Task Cancelling_and_the_first_attendance_of_the_day_never_both_win()
    {
        using var centre = await CentreAsync();
        for (var week = 0; week < 6; week++)
        {
            var day = Today.AddDays(-7 * week);
            var cancel = CancelRawAsync(centre, day);
            var save = SaveAsync(centre, day);
            using var cancelled = await cancel;
            using var saved = await save;
            Assert.True(
                (cancelled.StatusCode == HttpStatusCode.Created) != (saved.StatusCode == HttpStatusCode.OK),
                $"cancel {cancelled.StatusCode}, save {saved.StatusCode}");
        }
    }

    // ---- Make-ups ------------------------------------------------------------------------------

    [Fact]
    public async Task A_make_up_is_a_one_off_session_that_takes_attendance()
    {
        using var centre = await CentreAsync();
        await CancelAsync(centre, Today);

        // Moved to later the same day: the day has a session again.
        var made = await MakeUpAsync(centre, Today, "18:00:00", "19:30:00", replaces: Today, note: "نفس القاعة");
        Assert.Empty(made.Clashes);
        Assert.Equal(
            (Today, 2, new TimeOnly(18, 0), new TimeOnly(19, 30), Today, "نفس القاعة"),
            (made.Change!.Date, made.Change.Kind, made.Change.StartTime!.Value, made.Change.EndTime!.Value, made.Change.ReplacesDate!.Value, made.Change.Reason));
        Assert.Equal(made.Change.Id, (await SheetAsync(centre, Today)).MakeUp!.Id);
        await SaveOkAsync(centre, Today, AttendanceStatus.Present);

        // With attendance taken, neither row can be pulled from under it.
        Assert.Equal(["has_attendance"], await ErrorsAsync(await UndoAsync(centre, made.Change.Id), "id", HttpStatusCode.Conflict));

        var list = await ListAsync(centre.Employee, $"from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}");
        Assert.Equal([1, 2], list.Select(c => c.Kind).Order());
    }

    [Fact]
    public async Task A_make_up_needs_a_free_day_and_valid_times()
    {
        using var centre = await CentreAsync();
        var free = Today.AddDays(1);

        Assert.Equal(["already_meets"], await ErrorsAsync(await MakeUpRawAsync(centre, Today, "18:00:00", "19:00:00"), "date"));
        Assert.Equal(["invalid_times"], await ErrorsAsync(await MakeUpRawAsync(centre, free, "18:00:00", "18:00:00"), "endTime"));
        Assert.Equal(["not_found"], await ErrorsAsync(await MakeUpRawAsync(centre, free, "18:00:00", "19:00:00", replaces: Today), "replacesDate"));
        Assert.NotNull((await MakeUpAsync(centre, free, "18:00:00", "19:00:00")).Change);
        Assert.Equal(["duplicate"], await ErrorsAsync(await MakeUpRawAsync(centre, free, "20:00:00", "21:00:00"), "date", HttpStatusCode.Conflict));

        // The cancellation a same-day make-up stands on cannot be undone before it.
        var cancelled = await CancelAsync(centre, Today);
        var moved = await MakeUpAsync(centre, Today, "20:00:00", "21:00:00");
        Assert.Equal(["has_make_up"], await ErrorsAsync(await UndoAsync(centre, cancelled.Id), "id", HttpStatusCode.Conflict));
        await ReadAsync<Change>(await UndoAsync(centre, moved.Change!.Id));
        await ReadAsync<Change>(await UndoAsync(centre, cancelled.Id));
    }

    [Fact]
    public async Task A_teacher_busy_at_that_time_is_a_warning_the_manager_can_accept()
    {
        using var centre = await CentreAsync();
        var day = Today.AddDays(1);
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            var own = await db.Groups.SingleAsync(g => g.Id == centre.Group);
            var teacher = new Teacher { FullName = "Other Teacher" };
            Group New(string name, Teacher? other, bool active = true) => new()
            {
                Name = name,
                Number = 0,
                SubjectId = own.SubjectId,
                GradeId = own.GradeId,
                TeacherId = other is null ? own.TeacherId : 0,
                Teacher = other,
                IsActive = active,
                Schedules = [new GroupSchedule { Day = day.DayOfWeek, StartTime = new(18, 30), EndTime = new(20, 0) }],
            };
            db.AddRange(New("Same Teacher", null), New("Else", teacher), New("Archived", null, active: false));
            await db.SaveChangesAsync();
        }

        var asked = await MakeUpAsync(centre, day, "17:00:00", "19:00:00");
        Assert.Null(asked.Change);
        var clash = Assert.Single(asked.Clashes);
        Assert.Equal(("Same Teacher", new TimeOnly(18, 30), new TimeOnly(20, 0), false), (clash.GroupName, clash.StartTime, clash.EndTime, clash.MakeUp));
        Assert.Empty(await ListAsync(centre.Manager, $"from={day:yyyy-MM-dd}&to={day:yyyy-MM-dd}"));

        // Touching ends are no clash; neither is the other group's session once it is cancelled.
        Assert.NotNull((await MakeUpAsync(centre, day.AddDays(7), "17:00:00", "18:30:00")).Change);
        await CancelAsync(centre, day.AddDays(14), group: clash.GroupId);
        Assert.NotNull((await MakeUpAsync(centre, day.AddDays(14), "17:00:00", "19:00:00")).Change);

        // The other group moved onto that same time: its make-up counts too.
        var again = await MakeUpAsync(centre, day.AddDays(14), "18:00:00", "19:00:00", group: clash.GroupId);
        Assert.Null(again.Change);
        Assert.Equal((centre.Group, true), again.Clashes.Select(c => (c.GroupId, c.MakeUp)).Single());

        Assert.NotNull((await MakeUpAsync(centre, day, "17:00:00", "19:00:00", allowClash: true)).Change);
    }

    // ---- Pay -----------------------------------------------------------------------------------

    [Fact]
    public async Task Pay_per_session_leaves_out_cancelled_sessions_and_counts_make_ups()
    {
        using var centre = await CentreAsync();
        var month = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-1);
        using (var rule = await centre.Manager.SendAsync(HttpMethod.Put, $"/api/payroll/rules/{centre.Group}",
            new { kind = 2, amountPiasters = 10000, from = month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }))
        {
            Assert.True(rule.IsSuccessStatusCode, await rule.Content.ReadAsStringAsync());
        }

        var meeting = month;
        while (meeting.DayOfWeek != Today.DayOfWeek)
        {
            meeting = meeting.AddDays(1);
        }

        await SaveOkAsync(centre, meeting, AttendanceStatus.Present);
        await CancelAsync(centre, meeting.AddDays(7));
        var free = meeting.AddDays(8);
        Assert.NotNull((await MakeUpAsync(centre, free, "10:00:00", "11:00:00", replaces: meeting.AddDays(7))).Change);

        // A make-up counts once it is held, like any session.
        Assert.Equal((1, 1, 0, 10000), await LineAsync(centre, month));
        await SaveOkAsync(centre, free, AttendanceStatus.Present);
        Assert.Equal((2, 1, 1, 20000), await LineAsync(centre, month));
    }

    // ---- Messages ------------------------------------------------------------------------------

    [Fact]
    public async Task Each_family_gets_one_message_with_the_cancellation_and_the_new_time()
    {
        using var centre = await CentreAsync();
        var date = Today.AddDays(3);
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            var grade = centre.Data.GradeId;
            Student New(string name, string? guardian, string? phone) => new()
            {
                FullName = name, GradeId = grade, GuardianName = guardian, GuardianPhone = phone, JoinedOn = Today,
            };
            var list = new[] { New("Ali", "Mr Hassan", "01011112222"), New("Omar", "Mr Hassan", "01011112222"), New("No Phone", null, null), New("Left", null, "01099998888") };
            db.AddRange(list);
            db.AddRange(list.Select((s, i) => new Enrollment
            {
                Student = s, GroupId = centre.Group, EnrolledOn = Today.AddDays(-5), LeftOn = i == 3 ? Today : null,
            }));
            await db.SaveChangesAsync();
        }

        var change = await CancelAsync(centre, date, "عطلة رسمية");
        var before = await MessagesAsync(centre, change.Id);
        Assert.Equal(3, before.Count);
        Assert.Null(before.Single(m => m.Students.Contains("No Phone")).Phone);
        Assert.DoesNotContain(before, m => m.Students.Contains("Left"));
        var family = before.Single(m => m.Phone == "201011112222");
        Assert.Equal(["Ali", "Omar"], family.Students.Order(StringComparer.Ordinal));
        Assert.Contains("Mr Hassan", family.Text, StringComparison.Ordinal);
        Assert.Contains("Change Group", family.Text, StringComparison.Ordinal);
        Assert.Contains("عطلة رسمية", family.Text, StringComparison.Ordinal);
        Assert.Contains(date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), family.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("تعويضية", family.Text, StringComparison.Ordinal);

        var makeUp = await MakeUpAsync(centre, date.AddDays(1), "17:00:00", "18:30:00", replaces: date, allowClash: true);
        foreach (var id in new[] { change.Id, makeUp.Change!.Id })
        {
            var text = (await MessagesAsync(centre, id)).First(m => m.Phone == "201011112222").Text;
            Assert.Contains("عطلة رسمية", text, StringComparison.Ordinal);
            Assert.Contains(date.AddDays(1).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), text, StringComparison.Ordinal);
            Assert.Contains("5:00", text, StringComparison.Ordinal);
        }
    }

    // ---- Who and where ---------------------------------------------------------------------------

    [Fact]
    public async Task Changing_sessions_needs_the_groups_permission_and_is_recorded()
    {
        using var centre = await CentreAsync();
        var change = await CancelAsync(centre, Today, "سبب");
        var made = await MakeUpAsync(centre, Today.AddDays(1), "17:00:00", "18:00:00");
        await ReadAsync<Change>(await UndoAsync(centre, change.Id));
        Assert.Equal("Change Manager", change.CreatedByName);

        // The employee has no permissions but sees the changes.
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            await db.Users.Where(u => u.CentreId == centre.Entity.Id && u.Email == null)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Permissions, default(StaffRights)));
        }

        Assert.Single(await ListAsync(centre.Employee, $"from={Today:yyyy-MM-dd}&to={Today.AddDays(7):yyyy-MM-dd}"));
        using (var refused = await centre.Employee.PostAsync($"/api/groups/{centre.Group}/session-changes/cancel", new { date = Today, reason = "x" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using (var refused = await centre.Employee.SendAsync(HttpMethod.Delete, $"/api/groups/{centre.Group}/session-changes/{made.Change!.Id}", null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        await using var read = fixture.CreateDbContext(centre.Entity);
        var actions = await read.AuditEntries.AsNoTracking()
            .Where(a => a.CentreId == centre.Entity.Id && a.Action.StartsWith("students.session_"))
            .OrderBy(a => a.Id).Select(a => a.Action).ToListAsync();
        Assert.Equal(["students.session_cancelled", "students.session_make_up_added", "students.session_change_undone"], actions);
    }

    [Fact]
    public async Task Another_centres_group_and_changes_do_not_exist_here()
    {
        using var centre = await CentreAsync();
        using var other = await CentreAsync();
        var foreign = await CancelAsync(other, Today);

        foreach (var response in new[]
        {
            await CancelRawAsync(centre, Today, group: other.Group),
            await MakeUpRawAsync(centre, Today.AddDays(1), "17:00:00", "18:00:00", group: other.Group),
            await UndoAsync(centre, foreign.Id),
            await centre.Manager.SendAsync(HttpMethod.Delete, $"/api/groups/{other.Group}/session-changes/{foreign.Id}", null),
            await centre.Manager.GetAsync($"/api/groups/{other.Group}/session-changes/{foreign.Id}/messages"),
        })
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        Assert.Empty(await ListAsync(centre.Manager, $"from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}"));
        Assert.Empty(await ListAsync(centre.Manager, $"from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}&groupId={other.Group}"));
        Assert.Single(await ListAsync(other.Manager, $"from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}"));
    }

    [Fact]
    public async Task A_teacher_sees_the_changes_of_their_own_groups_and_makes_none()
    {
        using var centre = await CentreAsync();
        int otherGroup;
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            var own = await db.Groups.SingleAsync(g => g.Id == centre.Group);
            var group = new Group
            {
                Name = "Not Theirs",
                SubjectId = own.SubjectId,
                GradeId = own.GradeId,
                Teacher = new Teacher { FullName = "Second" },
                Schedules = [new GroupSchedule { Day = Today.DayOfWeek, StartTime = new(9, 0), EndTime = new(10, 0) }],
            };
            db.Add(group);
            await db.SaveChangesAsync();
            otherGroup = group.Id;
        }

        await CancelAsync(centre, Today);
        await CancelAsync(centre, Today, group: otherGroup);
        using (var account = await centre.Manager.PostAsync($"/api/teachers/{centre.Data.TeacherId}/account",
            new { phone = "01155556666", password = TestUsers.Password, showStudentPhones = false }))
        {
            Assert.True(account.IsSuccessStatusCode, await account.Content.ReadAsStringAsync());
        }

        await fixture.KeepPasswordsAsync(centre.Host);
        using var teacher = await SignInAsync(centre.Host, "01155556666");
        var seen = await ReadAsync<List<Change>>(await teacher.GetAsync($"/api/teacher/session-changes?from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}"));
        Assert.Equal([centre.Group], seen.Select(c => c.GroupId));
        using var refused = await teacher.PostAsync($"/api/groups/{centre.Group}/session-changes/cancel", new { date = Today.AddDays(3), reason = "x" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(["session_cancelled"], await ErrorsAsync(
            await teacher.SendAsync(HttpMethod.Put, $"/api/teacher/groups/{centre.Group}/sessions/{Today:yyyy-MM-dd}",
                new { records = new[] { new { studentId = centre.Data.StudentId, status = 1 } } }), "date"));
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    private static async Task<(int Sessions, int Cancelled, int MakeUps, int Due)> LineAsync(Centre centre, DateOnly month)
    {
        var statement = await ReadAsync<Statement>(await centre.Manager.GetAsync($"/api/payroll?month={month:yyyy-MM}"));
        var line = statement.Teachers.SelectMany(t => t.Lines).Single(l => l.GroupId == centre.Group);
        return (line.Sessions, line.CancelledSessions, line.MakeUpSessions, line.DuePiasters);
    }

    private static Task<HttpResponseMessage> CancelRawAsync(Centre centre, DateOnly date, string reason = "اعتذار", int? group = null) =>
        centre.Manager.PostAsync($"/api/groups/{group ?? centre.Group}/session-changes/cancel", new { date, reason });

    private static async Task<Change> CancelAsync(Centre centre, DateOnly date, string reason = "اعتذار", int? group = null) =>
        await ReadAsync<Change>(await CancelRawAsync(centre, date, reason, group), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> MakeUpRawAsync(
        Centre centre, DateOnly date, string start, string end, DateOnly? replaces = null, string? note = null, bool allowClash = false, int? group = null) =>
        centre.Manager.PostAsync($"/api/groups/{group ?? centre.Group}/session-changes/make-up",
            new { date, startTime = start, endTime = end, replacesDate = replaces, note, allowClash });

    private static async Task<MakeUpAnswer> MakeUpAsync(
        Centre centre, DateOnly date, string start, string end, DateOnly? replaces = null, string? note = null, bool allowClash = false, int? group = null) =>
        await ReadAsync<MakeUpAnswer>(await MakeUpRawAsync(centre, date, start, end, replaces, note, allowClash, group));

    private static Task<HttpResponseMessage> UndoAsync(Centre centre, int id) =>
        centre.Manager.SendAsync(HttpMethod.Delete, $"/api/groups/{centre.Group}/session-changes/{id}", null);

    private static async Task<List<Change>> ListAsync(BrowserSession browser, string query) =>
        await ReadAsync<List<Change>>(await browser.GetAsync($"/api/session-changes?{query}"));

    private static async Task<List<Message>> MessagesAsync(Centre centre, int id) =>
        await ReadAsync<List<Message>>(await centre.Manager.GetAsync($"/api/groups/{centre.Group}/session-changes/{id}/messages"));

    private static async Task<Sheet> SheetAsync(Centre centre, DateOnly date) =>
        await ReadAsync<Sheet>(await centre.Manager.GetAsync($"/api/groups/{centre.Group}/sessions/{date:yyyy-MM-dd}"));

    private static Task<HttpResponseMessage> SaveAsync(Centre centre, DateOnly date, AttendanceStatus status = AttendanceStatus.Present) =>
        centre.Employee.SendAsync(HttpMethod.Put, $"/api/groups/{centre.Group}/sessions/{date:yyyy-MM-dd}",
            new { records = new[] { new { studentId = centre.Data.StudentId, status = (int)status } } });

    private static async Task SaveOkAsync(Centre centre, DateOnly date, AttendanceStatus status)
    {
        using var response = await SaveAsync(centre, date, status);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> ScanAsync(Centre centre) =>
        centre.Employee.PostAsync($"/api/groups/{centre.Group}/scan", new { code = "1-1" });

    private async Task<Centre> CentreAsync(DayOfWeek? day = null)
    {
        var slug = "c" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        int centreId;
        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            centreId = (await ReadAsync<CentreDetail>(
                await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = host, planId = Plan.FullId }),
                HttpStatusCode.Created)).Id;
        }

        ApplicationUser recorder;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            recorder = TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Change Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Change Employee", null, "01000000008", TestUsers.Password, Roles.Employee)));
        }

        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Change", recorder);
        await using (var db = fixture.CreateDbContext(entity))
        {
            var days = day is { } only ? [only] : new[] { Today.DayOfWeek, Today.AddDays(3).DayOfWeek };
            db.AddRange(days.Select(d => new GroupSchedule { GroupId = data.GroupId, Day = d, StartTime = new(16, 0), EndTime = new(17, 30) }));
            await db.SaveChangesAsync();
        }

        var manager = await SignInAsync(host, $"manager@{host}");
        using (var payroll = await manager.SendAsync(HttpMethod.Put, "/api/features/teacher_payroll", new { enabled = true }))
        {
            Assert.Equal(HttpStatusCode.OK, payroll.StatusCode);
        }

        return new Centre(entity, host, data, manager, await SignInAsync(host, "01000000008"));
    }

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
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
}
