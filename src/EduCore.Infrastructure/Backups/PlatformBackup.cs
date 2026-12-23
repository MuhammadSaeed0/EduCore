using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EduCore.Infrastructure.Backups;

/// <summary>What a backup holds: the format, when and by which version it was taken, and every table.</summary>
public sealed record BackupManifest(
    string Format,
    int FormatVersion,
    DateTime CreatedAtUtc,
    string AppVersion,
    string Migration,
    IReadOnlyList<BackupManifestTable> Tables)
{
    public const string FormatName = "educore-backup";
    public const int CurrentFormatVersion = 1;
    public const string FileName = "manifest.json";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
}

public sealed record BackupManifestTable(string Schema, string Name, string File, long Rows, IReadOnlyList<BackupColumn> Columns);

/// <summary>A column as stored: its name, its .NET type (how values are written) and its SQL type.</summary>
public sealed record BackupColumn(string Name, string Type, string SqlType);

public sealed record BackupStatus(DateTime? LastBackupAtUtc, string? LastBackupBy, bool Overdue);

/// <summary>
/// A logical backup of the whole database for the platform: every table of the model (platform,
/// centre and identity tables alike) as JSON lines, one file per table, plus a manifest with the row
/// counts, the app version and the migration the schema is at. It goes to the
/// download and is never kept on the server. <see cref="BackupRestore"/> loads it into a fresh database.
/// </summary>
public sealed class PlatformBackup(EduCoreDbContext db, AuditLog audit, TimeProvider clock, Common.CentreClock cairo)
{
    /// <summary>A backup older than this is reported as overdue on the platform home.</summary>
    public static readonly TimeSpan OverdueAfter = TimeSpan.FromDays(7);

    /// <summary>Named by the time in Cairo, as people there read it.</summary>
    public string FileName() => $"educore-backup-{cairo.Now:yyyy-MM-dd-HHmm}.zip";

    /// <summary>Records the backup (platform-wide, no centre). Called before the file is written.</summary>
    public Task RecordAsync(CancellationToken cancellationToken) =>
        audit.RecordNowAsync(AuditActions.BackupTaken, "platform", null, null, cancellationToken);

    public async Task<BackupStatus> StatusAsync(CancellationToken cancellationToken)
    {
        var last = await db.AuditEntries.AsNoTracking()
            .Where(e => e.CentreId == null && e.Action == AuditActions.BackupTaken)
            .OrderByDescending(e => e.Id)
            .Select(e => new { e.CreatedAtUtc, e.ActorName })
            .FirstOrDefaultAsync(cancellationToken);
        var overdue = last is null || clock.GetUtcNow().UtcDateTime - last.CreatedAtUtc > OverdueAfter;
        return new BackupStatus(last?.CreatedAtUtc, last?.ActorName, overdue);
    }

    public async Task WriteAsync(Stream output, string appVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        var migration = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).LastOrDefault() ?? "";
        var tables = new List<BackupManifestTable>();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            // One repeatable-read transaction, so the tables agree with each other. Reading into the
            // temporary file takes seconds; writers wait at most that long.
            await using var transaction = await db.Database.GetDbConnection().BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
            await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8, cancellationToken);
            foreach (var table in BackupTables.All(db))
            {
                await using var command = db.Database.GetDbConnection().CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"SELECT * FROM {table.Quoted}";
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                var columns = Enumerable.Range(0, reader.FieldCount)
                    .Select(i => new BackupColumn(reader.GetName(i), reader.GetFieldType(i).FullName!, reader.GetDataTypeName(i)))
                    .ToList();
                var file = $"tables/{table.Schema}.{table.Name}.jsonl";
                var entry = zip.CreateEntry(file, CompressionLevel.Optimal);
                long rows = 0;
                await using (var stream = await entry.OpenAsync(cancellationToken))
                {
                    var newline = "\n"u8.ToArray();
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        await using (var json = new Utf8JsonWriter(stream))
                        {
                            WriteRow(json, reader);
                        }

                        await stream.WriteAsync(newline, cancellationToken);
                        rows++;
                    }
                }

                tables.Add(new BackupManifestTable(table.Schema, table.Name, file, rows, columns));
            }

            var manifest = new BackupManifest(
                BackupManifest.FormatName,
                BackupManifest.CurrentFormatVersion,
                clock.GetUtcNow().UtcDateTime,
                appVersion,
                migration,
                tables);
            var manifestEntry = zip.CreateEntry(BackupManifest.FileName, CompressionLevel.Optimal);
            await using (var stream = await manifestEntry.OpenAsync(cancellationToken))
            {
                await JsonSerializer.SerializeAsync(stream, manifest, BackupManifest.Json, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>One row as a JSON array, in column order; see <see cref="BackupValues"/> for the encoding.</summary>
    private static void WriteRow(Utf8JsonWriter json, DbDataReader reader)
    {
        json.WriteStartArray();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            BackupValues.Write(json, reader.IsDBNull(i) ? null : reader.GetValue(i));
        }

        json.WriteEndArray();
        json.Flush();
    }
}

/// <summary>How a value is written in a backup and read back: numbers and booleans as JSON, the rest as text.</summary>
public static class BackupValues
{
    public static void Write(Utf8JsonWriter json, object? value)
    {
        ArgumentNullException.ThrowIfNull(json);
        switch (value)
        {
            case null: json.WriteNullValue(); break;
            case string s: json.WriteStringValue(s); break;
            case bool b: json.WriteBooleanValue(b); break;
            case int n: json.WriteNumberValue(n); break;
            case long n: json.WriteNumberValue(n); break;
            case short n: json.WriteNumberValue(n); break;
            case byte n: json.WriteNumberValue(n); break;
            case decimal n: json.WriteNumberValue(n); break;
            case double n: json.WriteNumberValue(n); break;
            case float n: json.WriteNumberValue(n); break;
            case DateTime d: json.WriteStringValue(d.ToString("O", CultureInfo.InvariantCulture)); break;
            case DateTimeOffset d: json.WriteStringValue(d.ToString("O", CultureInfo.InvariantCulture)); break;
            case TimeSpan t: json.WriteStringValue(t.ToString("c", CultureInfo.InvariantCulture)); break;
            case Guid g: json.WriteStringValue(g); break;
            case byte[] bytes: json.WriteBase64StringValue(bytes); break;
            default: throw new NotSupportedException($"A backup cannot hold a value of type {value.GetType()}.");
        }
    }

    public static object Read(JsonElement element, Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (element.ValueKind == JsonValueKind.Null)
        {
            return DBNull.Value;
        }

        return type switch
        {
            _ when type == typeof(string) => element.GetString()!,
            _ when type == typeof(bool) => element.GetBoolean(),
            _ when type == typeof(int) => element.GetInt32(),
            _ when type == typeof(long) => element.GetInt64(),
            _ when type == typeof(short) => element.GetInt16(),
            _ when type == typeof(byte) => element.GetByte(),
            _ when type == typeof(decimal) => element.GetDecimal(),
            _ when type == typeof(double) => element.GetDouble(),
            _ when type == typeof(float) => element.GetSingle(),
            _ when type == typeof(DateTime) => DateTime.Parse(element.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            _ when type == typeof(DateTimeOffset) => DateTimeOffset.Parse(element.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            _ when type == typeof(TimeSpan) => TimeSpan.ParseExact(element.GetString()!, "c", CultureInfo.InvariantCulture),
            _ when type == typeof(Guid) => element.GetGuid(),
            _ when type == typeof(byte[]) => element.GetBytesFromBase64(),
            _ => throw new NotSupportedException($"A backup cannot hold a value of type {type}."),
        };
    }

    /// <summary>The .NET types a manifest may name.</summary>
    public static Type TypeOf(string name) => name switch
    {
        "System.String" => typeof(string),
        "System.Boolean" => typeof(bool),
        "System.Int32" => typeof(int),
        "System.Int64" => typeof(long),
        "System.Int16" => typeof(short),
        "System.Byte" => typeof(byte),
        "System.Decimal" => typeof(decimal),
        "System.Double" => typeof(double),
        "System.Single" => typeof(float),
        "System.DateTime" => typeof(DateTime),
        "System.DateTimeOffset" => typeof(DateTimeOffset),
        "System.TimeSpan" => typeof(TimeSpan),
        "System.Guid" => typeof(Guid),
        "System.Byte[]" => typeof(byte[]),
        _ => throw new NotSupportedException($"A backup cannot hold a value of type {name}."),
    };
}
