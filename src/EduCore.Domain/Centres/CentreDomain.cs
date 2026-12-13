namespace EduCore.Domain.Centres;

/// <summary>
/// A host name registered to a centre. Requests are mapped to a tenant by matching
/// the incoming host against these records. A host belongs to at most one centre.
/// </summary>
public class CentreDomain
{
    /// <summary>Maximum length of a DNS host name.</summary>
    public const int HostNameMaxLength = 253;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public Centre? Centre { get; set; }

    /// <summary>Lower-case host name without scheme, port or trailing dot, e.g. "alnoor.com".</summary>
    public string HostName { get; set; } = "";

    /// <summary>The canonical domain of the centre. At most one per centre.</summary>
    public bool IsPrimary { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Normalises a host name for storage and lookup.</summary>
    public static string Normalize(string hostName) =>
        hostName.Trim().TrimEnd('.').ToLowerInvariant();
}
