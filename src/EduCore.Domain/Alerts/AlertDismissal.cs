using EduCore.Domain.Common;

namespace EduCore.Domain.Alerts;

/// <summary>
/// An alert one person dismissed. It stays hidden for them while everything in it is in
/// <see cref="Members"/>; something new brings it back.
/// </summary>
public class AlertDismissal : ITenantEntity
{
    public const int KindMaxLength = 30;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int UserId { get; set; }

    public string Kind { get; set; } = "";

    /// <summary>What was in the alert, one word each, separated by spaces.</summary>
    public string Members { get; set; } = "";

    public DateTime DismissedAtUtc { get; set; }
}
