using EduCore.Domain.Common;

namespace EduCore.Domain.Expenses;

/// <summary>What money was spent on (stored as a number; names are shown by the client).</summary>
public enum ExpenseCategory : byte
{
    Rent = 1,
    StaffSalaries = 2,
    Utilities = 3,
    Supplies = 4,
    Marketing = 5,
    Maintenance = 6,
    Other = 99,
}

/// <summary>
/// Money the centre spent. Like payments, expenses are never edited or deleted: a mistake is
/// voided by a manager with a reason and stays in the history. The recorder and voider come
/// from the signed-in user, never from the request.
/// </summary>
public class Expense : ITenantEntity
{
    public const int DescriptionMaxLength = 200;
    public const int VoidReasonMaxLength = 200;
    public const int UserNameMaxLength = 150;

    /// <summary>Upper bound for one expense, in piasters (1,000,000 EGP).</summary>
    public const int MaxAmountPiasters = 100_000_000;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>Sequential per centre, shown in the list and the audit trail.</summary>
    public int Number { get; set; }

    public ExpenseCategory Category { get; set; }

    public int AmountPiasters { get; set; }

    public DateOnly SpentOn { get; set; }

    public string Description { get; set; } = "";

    public int RecordedByUserId { get; set; }

    public string RecordedByName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? VoidedAtUtc { get; set; }

    public int? VoidedByUserId { get; set; }

    public string? VoidedByName { get; set; }

    public string? VoidReason { get; set; }

    public bool IsVoided => VoidedAtUtc is not null;
}
