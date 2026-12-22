namespace EduCore.Domain.Common;

/// <summary>
/// A row with a short number of its own inside its centre: 1 for the first, then 2, 3 and so on.
/// Given when the row is first saved; never reused or changed.
/// </summary>
public interface INumberedEntity : ITenantEntity
{
    int Number { get; set; }
}
