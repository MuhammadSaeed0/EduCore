using EduCore.Infrastructure;
using EduCore.Infrastructure.Backups;

namespace EduCore.Api.Backups;

/// <summary>
/// <c>dotnet run --project src/EduCore.Api -- restore-backup &lt;backup.zip&gt; [--connection "&lt;connection string&gt;"]</c>
/// loads a platform backup into a new, empty database and exits; the web app does not start.
/// Without <c>--connection</c> it uses ConnectionStrings:EduCore, as the app does.
/// </summary>
public static class RestoreCommand
{
    public const string Name = "restore-backup";

    public static async Task<int> RunAsync(string[] args, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(configuration);
        if (args.Length < 2 || args[1].StartsWith("--", StringComparison.Ordinal))
        {
            await Console.Error.WriteLineAsync($"Usage: {Name} <backup.zip> [--connection \"<connection string>\"]");
            return 2;
        }

        var connection = configuration["connection"] ?? configuration.GetConnectionString(DependencyInjection.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connection))
        {
            await Console.Error.WriteLineAsync("No connection string: pass --connection or set ConnectionStrings:EduCore.");
            return 2;
        }

        try
        {
            var tables = await BackupRestore.RestoreAsync(args[1], connection, Console.Out);
            Console.WriteLine($"Restored {tables.Count} tables, {tables.Sum(t => t.Rows)} rows.");
            return 0;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or Microsoft.Data.SqlClient.SqlException)
        {
            await Console.Error.WriteLineAsync("Restore failed, nothing was changed: " + e.Message);
            return 1;
        }
    }
}
