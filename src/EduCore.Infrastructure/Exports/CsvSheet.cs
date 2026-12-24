using System.Globalization;
using System.Text;
using EduCore.Infrastructure.Backups;

namespace EduCore.Infrastructure.Exports;

/// <summary>
/// One list as a CSV file Excel opens as it is: UTF-8 with a BOM (so Arabic reads right), commas
/// between cells, CRLF between rows. The cell helpers return text already escaped for CSV; text
/// that Excel would run as a formula is defused.
/// </summary>
public sealed class CsvSheet
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private readonly StringBuilder text = new();

    public CsvSheet(params string[] headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        Line(headers.Select(Text));
    }

    /// <summary>Data rows written so far (the header row not counted).</summary>
    public int Rows { get; private set; }

    /// <summary>Adds a row of cells made with the helpers below.</summary>
    public void Add(params string[] cells)
    {
        Line(cells);
        Rows++;
    }

    public byte[] ToBytes() => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];

    public static string Text(string? value) => value is null ? "" : CentreExport.Field(CentreExport.Defuse(value));

    /// <summary>
    /// A phone number Excel keeps as text, leading zero included: digits are written as the
    /// formula ="0100…", which Excel shows as the number itself. Anything else is plain text.
    /// </summary>
    public static string Phone(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        var digits = value.StartsWith('+') ? value.AsSpan(1) : value.AsSpan();
        return digits.Length > 0 && !digits.ContainsAnyExceptInRange('0', '9')
            ? CentreExport.Field($"=\"{value}\"")
            : Text(value);
    }

    /// <summary>Piasters as pounds with two decimals: 35050 → 350.50.</summary>
    public static string Money(long piasters) => (piasters / 100m).ToString("0.00", Invariant);

    public static string Money(long? piasters) => piasters is { } value ? Money(value) : "";

    /// <summary>dd/MM/yyyy.</summary>
    public static string Date(DateOnly? date) => date?.ToString("dd/MM/yyyy", Invariant) ?? "";

    /// <summary>MM/yyyy.</summary>
    public static string Month(DateOnly month) => month.ToString("MM/yyyy", Invariant);

    /// <summary>A moment stored in UTC, as Cairo's dd/MM/yyyy HH:mm.</summary>
    public static string DateTime(DateTime utc) =>
        Common.CentreClock.InCairo(utc).ToString("dd/MM/yyyy HH:mm", Invariant);

    public static string Number(long value) => value.ToString(Invariant);

    public static string YesNo(bool value) => value ? "نعم" : "لا";

    private void Line(IEnumerable<string> cells)
    {
        text.AppendJoin(',', cells);
        text.Append("\r\n");
    }
}
