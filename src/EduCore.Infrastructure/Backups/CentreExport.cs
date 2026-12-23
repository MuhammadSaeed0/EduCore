using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Backups;

/// <summary>
/// A copy of everything the request's centre owns: one CSV file per table (UTF-8 with a BOM, so
/// Excel reads Arabic), zipped. Rows come from the centre of
/// the tenant context only; no other centre's row is ever read. What the platform bills the centre
/// stays out, as it does from the centre's own audit view.
/// </summary>
public sealed class CentreExport(EduCoreDbContext db, ITenantContext tenant, AuditLog audit)
{
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);

    /// <summary>The download's file name, e.g. "alnoor-2026-12-24.zip".</summary>
    public string FileName(DateOnly today) => $"{tenant.Tenant.Slug}-{today:yyyy-MM-dd}.zip";

    /// <summary>Records the download in the centre's audit trail. Called before the file is written.</summary>
    public Task RecordAsync(CancellationToken cancellationToken) =>
        audit.RecordNowAsync(AuditActions.DataExported, "centre", tenant.Tenant.Slug, null, cancellationToken);

    public async Task WriteAsync(Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!tenant.IsResolved)
        {
            throw new InvalidOperationException("A centre export needs the request's centre.");
        }

        var centreId = tenant.CentreId;
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8, cancellationToken);
            foreach (var table in BackupTables.ForCentre(db))
            {
                await using var command = db.Database.GetDbConnection().CreateCommand();
                command.CommandText = table.IsTenant
                    ? $"SELECT * FROM {table.Quoted} WHERE [CentreId] = @centre"
                    : $"SELECT * FROM {table.Quoted} WHERE [CentreId] = @centre AND [Action] NOT LIKE @billing";
                command.Parameters.Add(new SqlParameter("@centre", centreId));
                if (!table.IsTenant)
                {
                    command.Parameters.Add(new SqlParameter("@billing", AuditActions.BillingPrefix + "%"));
                }

                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                var entry = zip.CreateEntry(table.FileName + ".csv", CompressionLevel.Optimal);
                await using var stream = await entry.OpenAsync(cancellationToken);
                await using var writer = new StreamWriter(stream, Utf8WithBom);
                await WriteCsvAsync(reader, writer, cancellationToken);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task WriteCsvAsync(DbDataReader reader, StreamWriter writer, CancellationToken cancellationToken)
    {
        // Bytes (images) and row versions mean nothing in a spreadsheet.
        var columns = Enumerable.Range(0, reader.FieldCount)
            .Where(i => reader.GetFieldType(i) != typeof(byte[]))
            .ToList();
        await writer.WriteAsync(string.Join(',', columns.Select(i => Field(reader.GetName(i)))));
        await writer.WriteAsync("\r\n");
        while (await reader.ReadAsync(cancellationToken))
        {
            var line = new StringBuilder();
            foreach (var i in columns)
            {
                if (line.Length > 0 || i != columns[0])
                {
                    line.Append(',');
                }

                line.Append(reader.IsDBNull(i) ? "" : Value(reader.GetValue(i), reader.GetDataTypeName(i)));
            }

            line.Append("\r\n");
            await writer.WriteAsync(line, cancellationToken);
        }
    }

    private static string Value(object value, string sqlType) => value switch
    {
        DateTime d when string.Equals(sqlType, "date", StringComparison.OrdinalIgnoreCase) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
        TimeSpan t => t.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
        bool b => b ? "1" : "0",
        string s => Field(Defuse(s)),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => Field(value.ToString() ?? ""),
    };

    /// <summary>
    /// Text a spreadsheet would run as a formula (=, +, -, @ first) is kept as text with a leading
    /// apostrophe: names and notes are typed by people, and the file is opened in Excel.
    /// </summary>
    public static string Defuse(string text) =>
        text.Length > 0 && "=+-@\t\r".Contains(text[0], StringComparison.Ordinal) ? "'" + text : text;

    /// <summary>Quotes a field when it holds a comma, a quote or a line break.</summary>
    public static string Field(string text) =>
        text.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
}
