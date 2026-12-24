using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Tenancy;

namespace EduCore.Infrastructure.Exports;

/// <summary>The lists a centre can export to Excel, by the name used in file names and the audit trail.</summary>
public static class ExportLists
{
    public const string Students = "students";
    public const string Payments = "payments";
    public const string Charges = "charges";
    public const string Overdue = "overdue";
    public const string Absences = "absences";
    public const string Expenses = "expenses";
    public const string Payroll = "payroll";
    public const string Audit = "audit";
}

/// <summary>Names and records a list export of the request's centre.</summary>
public sealed class ListExport(ITenantContext tenant, CentreClock clock, AuditLog audit)
{
    /// <summary>e.g. "payments-alnoor-2026-12-24.csv", dated in Cairo.</summary>
    public string FileName(string list) => $"{list}-{tenant.Tenant.Slug}-{clock.Today:yyyy-MM-dd}.csv";

    /// <summary>Records who exported which list, with the filters used and how many rows it held.</summary>
    public Task RecordAsync(string list, object filters, int rows, CancellationToken cancellationToken) =>
        audit.RecordNowAsync(AuditActions.ListExported, "list", list, new { list, filters, rows }, cancellationToken);
}
