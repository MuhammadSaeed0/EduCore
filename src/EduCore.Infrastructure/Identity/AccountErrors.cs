using EduCore.Infrastructure.Common;

namespace EduCore.Infrastructure.Identity;

/// <summary>Maps <see cref="UserAccountService"/> and Identity error codes to a request field and an API error code.</summary>
internal static class AccountErrors
{
    public static (string Field, string Code) ToField(string code) => code switch
    {
        "invalid_full_name" => ("fullName", ErrorCodes.Required),
        "email_or_phone_required" => ("email", ErrorCodes.Required),
        "email_required" => ("email", ErrorCodes.Required),
        "invalid_email" => ("email", ErrorCodes.InvalidEmail),
        "duplicate_email" => ("email", ErrorCodes.Duplicate),
        "invalid_phone" => ("phone", ErrorCodes.InvalidPhone),
        "duplicate_phone" => ("phone", ErrorCodes.Duplicate),
        _ when code.StartsWith("Password", StringComparison.Ordinal) => ("password", ErrorCodes.WeakPassword),
        _ => ("form", code),
    };
}
