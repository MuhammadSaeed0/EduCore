using System.Data;
using System.IO.Compression;
using System.Text.Json;
using EduCore.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Backups;

/// <summary>
/// Loads a <see cref="PlatformBackup"/> into a fresh database. Run from a shell on a trusted
/// machine (see the README, "Restoring a backup"); it is never reachable over HTTP.
/// The database is migrated first and must then be at the backup's migration, and it must hold no
/// centre or user yet, so a live database is never overwritten by mistake. Rows keep their ids;
/// row versions are made anew. Everything happens in one transaction: all of it, or nothing.
/// </summary>
public static class BackupRestore
{
    public static async Task<IReadOnlyList<(string Table, long Rows)>> RestoreAsync(
        string zipPath,
        string connectionString,
        TextWriter log,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(log);

        await using var file = File.OpenRead(zipPath);
        await using var zip = await ZipArchive.CreateAsync(file, ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: null, cancellationToken);
        var manifest = await ReadManifestAsync(zip, cancellationToken);

        await using (var db = new EduCoreDbContext(new DbContextOptionsBuilder<EduCoreDbContext>().UseSqlServer(connectionString).Options))
        {
            await log.WriteLineAsync("Migrating the database…");
            await db.Database.MigrateAsync(cancellationToken);
            var migration = (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).LastOrDefault() ?? "";
            if (!string.Equals(migration, manifest.Migration, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"The backup is at migration {manifest.Migration} but this version of the app is at {migration}. " +
                    $"Restore with the app version that took it ({manifest.AppVersion}).");
            }

            if (await db.Centres.AnyAsync(cancellationToken) || await db.Users.AnyAsync(cancellationToken))
            {
                throw new InvalidOperationException("The database already holds centres or users. Restore into a new, empty database.");
            }
        }

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        // Rows are loaded table by table, so links between tables are checked once, at the end.
        foreach (var table in manifest.Tables)
        {
            await ExecuteAsync(connection, transaction, $"ALTER TABLE {Quoted(table)} NOCHECK CONSTRAINT ALL", cancellationToken);
            // Rows the migrations seeded (roles, plans) are replaced by the backup's own.
            await ExecuteAsync(connection, transaction, $"DELETE FROM {Quoted(table)}", cancellationToken);
        }

        var counts = new List<(string, long)>();
        foreach (var table in manifest.Tables)
        {
            var rows = await LoadAsync(zip, table, connection, transaction, cancellationToken);
            counts.Add((table.Name, rows));
            await log.WriteLineAsync($"{table.Name}: {rows} rows");
        }

        foreach (var table in manifest.Tables)
        {
            await ExecuteAsync(connection, transaction, $"ALTER TABLE {Quoted(table)} WITH CHECK CHECK CONSTRAINT ALL", cancellationToken);
        }

        foreach (var (table, rows) in counts)
        {
            var expected = manifest.Tables.First(t => t.Name == table).Rows;
            if (rows != expected)
            {
                throw new InvalidOperationException($"{table}: the backup lists {expected} rows but {rows} were loaded.");
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return counts;
    }

    public static async Task<BackupManifest> ReadManifestAsync(ZipArchive zip, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(zip);
        var entry = zip.GetEntry(BackupManifest.FileName)
            ?? throw new InvalidOperationException("This file is not an EduCore backup (no manifest).");
        await using var stream = await entry.OpenAsync(cancellationToken);
        var manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(stream, BackupManifest.Json, cancellationToken)
            ?? throw new InvalidOperationException("The backup's manifest is empty.");
        if (manifest.Format != BackupManifest.FormatName || manifest.FormatVersion != BackupManifest.CurrentFormatVersion)
        {
            throw new InvalidOperationException($"Unknown backup format {manifest.Format} {manifest.FormatVersion}.");
        }

        return manifest;
    }

    private static async Task<long> LoadAsync(ZipArchive zip, BackupManifestTable table, SqlConnection connection, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        // Row versions are given by the database and cannot be inserted.
        var columns = table.Columns
            .Select((c, i) => (Column: c, Index: i))
            .Where(c => !IsRowVersion(c.Column))
            .ToList();
        var data = new DataTable();
        foreach (var (column, _) in columns)
        {
            data.Columns.Add(column.Name, BackupValues.TypeOf(column.Type));
        }

        var entry = zip.GetEntry(table.File) ?? throw new InvalidOperationException($"The backup has no file for {table.Name}.");
        await using (var stream = await entry.OpenAsync(cancellationToken))
        using (var reader = new StreamReader(stream))
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.Length == 0)
                {
                    continue;
                }

                using var row = JsonDocument.Parse(line);
                var values = row.RootElement;
                var record = data.NewRow();
                for (var i = 0; i < columns.Count; i++)
                {
                    var (column, index) = columns[i];
                    record[i] = BackupValues.Read(values[index], BackupValues.TypeOf(column.Type));
                }

                data.Rows.Add(record);
            }
        }

        using var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls, transaction)
        {
            DestinationTableName = Quoted(table),
            BulkCopyTimeout = 0,
        };
        foreach (var (column, _) in columns)
        {
            bulk.ColumnMappings.Add(column.Name, column.Name);
        }

        await bulk.WriteToServerAsync(data, cancellationToken);
        return data.Rows.Count;
    }

    private static bool IsRowVersion(BackupColumn column) =>
        column.SqlType.Equals("timestamp", StringComparison.OrdinalIgnoreCase) || column.SqlType.Equals("rowversion", StringComparison.OrdinalIgnoreCase);

    private static string Quoted(BackupManifestTable table) => $"{BackupTable.Quote(table.Schema)}.{BackupTable.Quote(table.Name)}";

    private static async Task ExecuteAsync(SqlConnection connection, SqlTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = 0 };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
