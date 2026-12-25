using System.IO.Compression;
using System.Text.RegularExpressions;
using EduCore.Domain.OfflineCopies;
using EduCore.Infrastructure.Common;

namespace EduCore.Infrastructure.OfflineCopies;

/// <summary>
/// Checks an uploaded copy before it is kept: the ZIP that <c>npm run package</c> makes in the offline
/// repo, and with nothing in it that must not reach a customer. It is never unpacked here.
/// </summary>
public static partial class OfflinePackageFile
{
    /// <summary>The copy is a little over 1 MB; this leaves it room to grow.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;

    private const int MaxEntries = 5000;
    private const string DefaultName = "EduCore-Offline.zip";

    /// <summary>What a customer's copy starts from; without one of these it does not open.</summary>
    private static readonly string[] Needed = ["EduCore.cmd", "app/index.html", "launcher/server.ps1"];

    /// <summary>Keys, the log of codes, and someone's data.</summary>
    private static readonly HashSet<string> Forbidden =
        new([".pem", ".key", ".pfx", ".p12", ".env", ".jsonl", ".db", ".sqlite", ".sqlite3"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The error code that says why the file is refused; null when it is a good copy.</summary>
    public static string? Problem(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxBytes)
        {
            return ErrorCodes.TooLarge;
        }

        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxEntries)
            {
                return ErrorCodes.InvalidPackage;
            }

            var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
            if (names.Any(n => Forbidden.Contains(Path.GetExtension(n))))
            {
                return ErrorCodes.UnsafePackage;
            }

            // Everything sits in one folder, whatever it is called.
            var inside = names.Select(n => n[(n.IndexOf('/', StringComparison.Ordinal) + 1)..]).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Needed.All(inside.Contains) ? null : ErrorCodes.InvalidPackage;
        }
        catch (InvalidDataException)
        {
            return ErrorCodes.InvalidPackage;
        }
    }

    /// <summary>The uploaded name when it is a plain ZIP name, as it goes back in a header; a fixed one otherwise.</summary>
    public static string SafeName(string? name) =>
        name is { Length: <= OfflinePackage.FileNameMaxLength } && PlainZipName().IsMatch(name) ? name : DefaultName;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._ -]*\.zip\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlainZipName();
}
