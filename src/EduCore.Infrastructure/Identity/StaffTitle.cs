using EduCore.Domain.Common;

namespace EduCore.Infrastructure.Identity;

/// <summary>
/// A job title the centre's managers name, such as an accountant or the front desk, with what its
/// employees may do. Giving an employee a title gives them its permissions; changing the title
/// changes them for everyone who has it.
/// </summary>
public sealed class StaffTitle : ITenantEntity
{
    public const int NameMaxLength = 60;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public string Name { get; set; } = "";

    public StaffRights Permissions { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
