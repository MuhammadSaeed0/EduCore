using EduCore.Infrastructure.Identity;

namespace EduCore.Infrastructure.Common;

/// <summary>Normalises and checks user-entered values, recording problems in <see cref="ValidationErrors"/>.</summary>
public static class Input
{
    /// <summary>Trims; returns "" for null. Records "required" / "too_long".</summary>
    public static string RequiredText(string? value, int maxLength, string field, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var text = Collapse(value);
        if (text.Length == 0)
        {
            errors.Add(field, ErrorCodes.Required);
        }
        else if (text.Length > maxLength)
        {
            errors.Add(field, ErrorCodes.TooLong);
        }

        return text;
    }

    /// <summary>Trims; returns null for blank. Records "too_long".</summary>
    public static string? OptionalText(string? value, int maxLength, string field, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text.Length > maxLength)
        {
            errors.Add(field, ErrorCodes.TooLong);
        }

        return text;
    }

    /// <summary>Normalised phone digits, or null for blank. Records "invalid_phone".</summary>
    public static string? OptionalPhone(string? value, string field, ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var phone = LoginIdentifier.NormalizePhone(value);
        if (phone is null)
        {
            errors.Add(field, ErrorCodes.InvalidPhone);
        }

        return phone;
    }

    /// <summary>Trims and collapses inner runs of whitespace (names are compared for duplicates).</summary>
    private static string Collapse(string? value) =>
        string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
