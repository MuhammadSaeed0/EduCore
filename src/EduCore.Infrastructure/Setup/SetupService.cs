using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Setup;

/// <summary>The steps of the setup checklist, in the order a new centre does them.</summary>
public static class SetupSteps
{
    public const string Grades = "grades";
    public const string Subjects = "subjects";
    public const string Teacher = "teacher";
    public const string Group = "group";
    public const string Enrollment = "enrollment";
    public const string Branding = "branding";

    /// <summary>The WhatsApp payment reminder wording; a billing step, shown only while billing is on.</summary>
    public const string Reminder = "reminder";

    /// <summary>What has to exist before the checklist can be hidden.</summary>
    public static readonly IReadOnlyList<string> NeededToHide = [Grades, Subjects, Teacher, Group];
}

public sealed record SetupStep(string Key, bool Done);

/// <param name="Steps">Only the steps that apply to this centre (a disabled feature's step is left out).</param>
/// <param name="CanHide">The steps a centre needs to work are done, so a manager may hide the checklist.</param>
/// <param name="Hidden">A manager hid the checklist; it stays hidden for every manager of the centre.</param>
public sealed record SetupState(IReadOnlyList<SetupStep> Steps, bool CanHide, bool Hidden)
{
    public bool Complete => Steps.All(s => s.Done);
}

/// <summary>
/// The first-run checklist of a centre: what is set up and what is still missing. Reads only the
/// current centre's rows (the tenant filters apply) and counts only active ones.
/// </summary>
public sealed class SetupService(EduCoreDbContext db, ITenantContext tenant, FeatureService features)
{
    public async Task<SetupState> GetAsync(CancellationToken cancellationToken = default)
    {
        var centreId = tenant.CentreId;
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new { c.ReminderTemplate, c.ReminderTemplateReviewedAtUtc, c.SetupChecklistHiddenAtUtc })
            .FirstAsync(cancellationToken);

        var steps = new List<SetupStep>
        {
            new(SetupSteps.Grades, await db.Grades.AnyAsync(g => g.IsActive, cancellationToken)),
            new(SetupSteps.Subjects, await db.Subjects.AnyAsync(s => s.IsActive, cancellationToken)),
            new(SetupSteps.Teacher, await db.Teachers.AnyAsync(t => t.IsActive, cancellationToken)),
            new(SetupSteps.Group, await db.Groups.AnyAsync(g => g.IsActive && g.Schedules.Any(), cancellationToken)),
            new(SetupSteps.Enrollment, await db.Enrollments.AnyAsync(
                e => e.LeftOn == null && e.Student!.IsActive && e.Group!.IsActive, cancellationToken)),
            new(SetupSteps.Branding, await db.CentreBrandings.AnyAsync(
                b => b.LogoVersion != null || b.PrimaryColor != null, cancellationToken)),
        };

        if (await features.IsEnabledAsync(FeatureKeys.Billing, cancellationToken))
        {
            steps.Add(new(SetupSteps.Reminder, ReminderService.IsReviewed(centre.ReminderTemplate, centre.ReminderTemplateReviewedAtUtc)));
        }

        var canHide = steps.Where(s => SetupSteps.NeededToHide.Contains(s.Key)).All(s => s.Done);
        return new SetupState(steps, canHide, centre.SetupChecklistHiddenAtUtc is not null);
    }

    /// <summary>Hides the checklist for the centre, once the steps it needs to work are done.</summary>
    public async Task<Result<SetupState>> HideAsync(CancellationToken cancellationToken = default)
    {
        var state = await GetAsync(cancellationToken);
        if (!state.CanHide)
        {
            return Result<SetupState>.Invalid("steps", ErrorCodes.NotReady);
        }

        if (!state.Hidden)
        {
            var centreId = tenant.CentreId;
            var centre = await db.Centres.FirstAsync(c => c.Id == centreId, cancellationToken);
            centre.SetupChecklistHiddenAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result<SetupState>.Ok(state with { Hidden = true });
    }
}
