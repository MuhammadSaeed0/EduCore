using EduCore.Domain.Auditing;
using EduCore.Domain.Branding;
using EduCore.Domain.Common;
using EduCore.Domain.Limits;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EduCore.Infrastructure.Backups;

/// <summary>A table of the database, as the data model maps it.</summary>
public sealed record BackupTable(string Schema, string Name, string FileName, bool IsTenant)
{
    /// <summary>The table name quoted for SQL Server: [schema].[name].</summary>
    public string Quoted => $"{Quote(Schema)}.{Quote(Name)}";

    public static string Quote(string identifier) => "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";
}

/// <summary>Which tables the centre export and the platform backup read, taken from the data model.</summary>
public static class BackupTables
{
    /// <summary>
    /// Centre rows that are the platform's business, not the centre's: what the platform bills it,
    /// the plan limits and switches the platform sets, image bytes (the files themselves), and which
    /// alerts each person has put away.
    /// </summary>
    private static readonly HashSet<Type> NotInCentreExport =
    [
        typeof(Domain.PlatformBilling.CentreSubscription),
        typeof(Domain.PlatformBilling.CentrePayment),
        typeof(CentreLimit),
        typeof(CentreFeature),
        typeof(CentreImage),
        typeof(Domain.Alerts.AlertDismissal),
    ];

    /// <summary>Every table in the model (identity tables included), each once, in a stable order.</summary>
    public static IReadOnlyList<BackupTable> All(EduCoreDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Model.GetEntityTypes()
            .Where(e => e.GetTableName() is not null && e.FindOwnership() is null && e.GetViewName() is null)
            .Select(e => new BackupTable(e.GetSchema() ?? "dbo", e.GetTableName()!, e.GetTableName()!, IsTenant(e)))
            .DistinctBy(t => (t.Schema, t.Name))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The tables a centre gets in its own export: its tenant tables and its audit trail.</summary>
    public static IReadOnlyList<BackupTable> ForCentre(EduCoreDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        var audit = db.Model.FindEntityType(typeof(AuditEntry))!;
        return db.Model.GetEntityTypes()
            .Where(e => IsTenant(e) && !NotInCentreExport.Contains(e.ClrType) && e.GetTableName() is not null && e.FindOwnership() is null)
            .Append(audit)
            .Select(e => new BackupTable(e.GetSchema() ?? "dbo", e.GetTableName()!, e.GetTableName()!, IsTenant(e)))
            .DistinctBy(t => (t.Schema, t.Name))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsTenant(IReadOnlyEntityType entity) => typeof(ITenantEntity).IsAssignableFrom(entity.ClrType);
}
