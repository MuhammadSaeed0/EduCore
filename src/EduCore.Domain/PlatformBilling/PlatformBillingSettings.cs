namespace EduCore.Domain.PlatformBilling;

/// <summary>
/// What the platform puts on the papers and messages it sends centres about their subscription.
/// One row at most (<see cref="SingleId"/>); without one the defaults apply. Platform data: it is
/// not an ITenantEntity and centres never read it.
/// </summary>
public class PlatformBillingSettings
{
    public const int SingleId = 1;
    public const int IssuerNameMaxLength = 150;
    public const int ReminderTemplateMaxLength = 1000;

    public int Id { get; set; } = SingleId;

    /// <summary>The business the centre pays, as printed on its receipts. Null: not written yet.</summary>
    public string? IssuerName { get; set; }

    /// <summary>The platform's own wording of the renewal reminder. Null: the default wording.</summary>
    public string? ReminderTemplate { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
