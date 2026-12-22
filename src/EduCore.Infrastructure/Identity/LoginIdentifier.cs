using System.Globalization;
using System.Text;

namespace EduCore.Infrastructure.Identity;

/// <summary>
/// Interprets what a user typed in the sign-in box: an e-mail (contains '@') or a phone number.
/// Phone numbers are normalised to digits so "+20 100 000 0001", "0020-1000000001" and
/// Arabic-Indic digits all match the stored value "01000000001".
/// </summary>
public static class LoginIdentifier
{
    private const int MinPhoneDigits = 8;
    private const int MaxPhoneDigits = 15;

    public static bool IsEmail(string value) => value.Contains('@', StringComparison.Ordinal);

    /// <summary>
    /// Returns the normalised phone number, or null when the value is not a plausible phone number.
    /// Egyptian international prefixes (+20 / 0020) are converted to the national form (0…).
    /// </summary>
    public static string? NormalizePhone(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new StringBuilder(value.Length);
        var leadingPlus = false;
        foreach (var ch in value.Trim())
        {
            if (char.IsDigit(ch))
            {
                // Handles ASCII, Arabic-Indic (٠-٩) and Eastern Arabic-Indic (۰-۹) digits.
                digits.Append(((int)char.GetNumericValue(ch)).ToString(CultureInfo.InvariantCulture));
            }
            else if (ch == '+' && digits.Length == 0)
            {
                leadingPlus = true;
            }
            else if (ch is not (' ' or '-' or '(' or ')' or '.'))
            {
                return null;
            }
        }

        var number = digits.ToString();
        if (leadingPlus && number.StartsWith("20", StringComparison.Ordinal))
        {
            number = "0" + number[2..];
        }
        else if (number.StartsWith("0020", StringComparison.Ordinal))
        {
            number = "0" + number[4..];
        }

        return number.Length is >= MinPhoneDigits and <= MaxPhoneDigits ? number : null;
    }

    /// <summary>
    /// Reads a search box as part of a phone number: digits of any count (Arabic digits allowed),
    /// with spaces, dashes, dots or brackets between them and an optional leading "+". A leading
    /// "+20" or "0020" becomes "0", as phones are stored. Null when the text is not only that, so
    /// it is searched as a name instead (names never hold digits).
    /// </summary>
    public static string? PhoneSearchDigits(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var digits = new StringBuilder(value.Length);
        var leadingPlus = false;
        foreach (var ch in value.Trim())
        {
            if (char.IsDigit(ch))
            {
                digits.Append(((int)char.GetNumericValue(ch)).ToString(CultureInfo.InvariantCulture));
            }
            else if (ch == '+' && digits.Length == 0 && !leadingPlus)
            {
                leadingPlus = true;
            }
            else if (ch is not (' ' or '-' or '(' or ')' or '.'))
            {
                return null;
            }
        }

        var number = digits.ToString();
        if (leadingPlus && number.StartsWith("20", StringComparison.Ordinal))
        {
            number = "0" + number[2..];
        }
        else if (number.StartsWith("0020", StringComparison.Ordinal))
        {
            number = "0" + number[4..];
        }

        return number.Length > 0 ? number : null;
    }
}
