using EduCore.Domain.Common;
using EduCore.Domain.Students;

namespace EduCore.Domain.Billing;

/// <summary>
/// A payment reminder opened in WhatsApp for a guardian, about what the family owed up to a month.
/// The system only opens the message: whether it was sent is not known. This log is the record of
/// who was reminded and when; a row is deleted only when the person who opened it undoes it at once.
/// </summary>
public class GuardianReminder : ITenantEntity
{
    public const int PhoneMaxLength = 20;
    public const int UserNameMaxLength = 150;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>First day of the month whose list the family was reminded from.</summary>
    public DateOnly Month { get; set; }

    /// <summary>The WhatsApp number in international form, digits only (201…).</summary>
    public string Phone { get; set; } = "";

    /// <summary>What the message asked for.</summary>
    public int AmountPiasters { get; set; }

    public int RecordedByUserId { get; set; }

    public string RecordedByName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }

    public ICollection<GuardianReminderStudent> Students { get; set; } = [];
}

/// <summary>A student the reminder was about.</summary>
public class GuardianReminderStudent : ITenantEntity
{
    public int Id { get; set; }

    public int CentreId { get; set; }

    public int ReminderId { get; set; }

    public GuardianReminder? Reminder { get; set; }

    public int StudentId { get; set; }

    public Student? Student { get; set; }
}
