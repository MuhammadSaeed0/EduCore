namespace EduCore.Infrastructure.Common;

public enum ResultStatus
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
}

/// <summary>
/// Outcome of an application operation. Errors map a field name (camelCase, as in the API)
/// to machine-readable codes such as "required", "not_found" or "duplicate".
/// "Not found" also covers rows of other centres: callers never learn they exist.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1000:Do not declare static members on generic types",
    Justification = "Factory methods are the intended way to build a result: Result<T>.Ok(value).")]
public sealed class Result<T>
{
    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    private Result(ResultStatus status, T? value, IReadOnlyDictionary<string, string[]> errors, string? message = null)
    {
        Status = status;
        Value = value;
        Errors = errors;
        Message = message;
    }

    /// <summary>A ready message in Arabic for the whole request (a reached limit), shown as-is.</summary>
    public string? Message { get; }

    public ResultStatus Status { get; }

    public T? Value { get; }

    public IReadOnlyDictionary<string, string[]> Errors { get; }

    public bool Succeeded => Status == ResultStatus.Ok;

    public static Result<T> Ok(T value) => new(ResultStatus.Ok, value, NoErrors);

    public static Result<T> NotFound() => new(ResultStatus.NotFound, default, NoErrors);

    public static Result<T> Invalid(ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new(ResultStatus.Invalid, default, errors.ToDictionary());
    }

    public static Result<T> Invalid(string field, string code) => Invalid(new ValidationErrors().Add(field, code));

    public static Result<T> Conflict(string field, string code) =>
        new(ResultStatus.Conflict, default, new ValidationErrors().Add(field, code).ToDictionary());

    /// <summary>A create refused by one of the centre's limits (409 limit_reached with the message).</summary>
    public static Result<T> LimitReached(string message) =>
        new(ResultStatus.Conflict, default, new ValidationErrors().Add("limit", ErrorCodes.LimitReached).ToDictionary(), message);

    /// <summary>Same failure, different value type.</summary>
    public Result<TOther> As<TOther>() =>
        Succeeded ? throw new InvalidOperationException("A successful result has a value.") : Result<TOther>.Failure(Status, Errors, Message);

    private static Result<T> Failure(ResultStatus status, IReadOnlyDictionary<string, string[]> errors, string? message) =>
        new(status, default, errors, message);
}

public sealed class ValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool Any => _errors.Count > 0;

    public ValidationErrors Add(string field, string code)
    {
        if (!_errors.TryGetValue(field, out var codes))
        {
            _errors[field] = codes = [];
        }

        codes.Add(code);
        return this;
    }

    public IReadOnlyDictionary<string, string[]> ToDictionary() =>
        _errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal);
}

public static class ErrorCodes
{
    public const string Required = "required";

    /// <summary>The centre reached a limit set by the platform; the result carries the message.</summary>
    public const string LimitReached = "limit_reached";

    /// <summary>The signed-in person is no longer an active manager of the centre (changed meanwhile).</summary>
    public const string NotManager = "not_manager";
    public const string IsManager = "is_manager";

    /// <summary>Only a master manager (or the owner) adds or changes managers.</summary>
    public const string NotMaster = "not_master";

    /// <summary>Only the centre's owner makes or unmakes master managers.</summary>
    public const string NotOwner = "not_owner";

    /// <summary>Nobody changes the centre's owner.</summary>
    public const string IsOwner = "is_owner";

    /// <summary>The account is an employee's, and the change is for managers only.</summary>
    public const string IsEmployee = "is_employee";
    public const string PermissionDenied = "permission_denied";
    public const string TooLong = "too_long";
    public const string OutOfRange = "out_of_range";
    public const string InvalidPhone = "invalid_phone";
    public const string NotFound = "not_found";
    public const string Archived = "archived";
    public const string Duplicate = "duplicate";
    public const string AlreadyEnrolled = "already_enrolled";
    public const string AlreadyEnded = "already_ended";

    /// <summary>Every seat of the group is taken.</summary>
    public const string GroupFull = "group_full";

    /// <summary>The group has a seat free and nobody waiting: the student can simply be enrolled.</summary>
    public const string HasSeats = "has_seats";
    public const string InvalidTimes = "invalid_times";
    public const string TooMany = "too_many";

    /// <summary>Something has to be done first (e.g. the setup steps before hiding their checklist).</summary>
    public const string NotReady = "not_ready";
    public const string BeforeStart = "before_start";
    public const string InFuture = "in_future";
    public const string NotEnrolled = "not_enrolled";

    /// <summary>The group's schedule has no session on that day.</summary>
    public const string NotScheduled = "not_scheduled";

    /// <summary>The group already has a session on that day.</summary>
    public const string AlreadyMeets = "already_meets";
    public const string SessionCancelled = "session_cancelled";

    /// <summary>Students' attendance is recorded for that day.</summary>
    public const string HasAttendance = "has_attendance";
    public const string HasMakeUp = "has_make_up";
    public const string Duplicated = "duplicated";
    public const string WrongStudent = "wrong_student";
    public const string ExceedsRemaining = "exceeds_remaining";
    public const string BelowPaid = "below_paid";
    public const string AlreadyVoided = "already_voided";

    /// <summary>More than what is left of the payment on that charge.</summary>
    public const string ExceedsPaid = "exceeds_paid";

    /// <summary>A refund cannot be dated before the payment it gives back.</summary>
    public const string BeforePayment = "before_payment";

    /// <summary>Part of the payment was given back, so it cannot be voided.</summary>
    public const string HasRefunds = "has_refunds";
    public const string BelowScores = "below_scores";
    public const string Busy = "busy";
    public const string NotInPlan = "not_in_plan";
    public const string InvalidSlug = "invalid_slug";
    public const string InvalidHost = "invalid_host";
    public const string Reserved = "reserved";
    public const string IsPrimary = "is_primary";
    public const string Overlaps = "overlaps";
    public const string InvalidEmail = "invalid_email";
    public const string WeakPassword = "weak_password";

    /// <summary>The new password is the one the account already has.</summary>
    public const string SamePassword = "same_password";

    /// <summary>The account still has a password someone else gave it; its person chooses their own first.</summary>
    public const string MustChangePassword = "must_change_password";

    /// <summary>The change would apply to the signed-in user's own account.</summary>
    public const string Self = "self";

    /// <summary>The account recorded payments, expenses or settings, so it can only be deactivated.</summary>
    public const string HasRecords = "has_records";
    public const string InvalidColor = "invalid_color";
    public const string LowContrast = "low_contrast";
    public const string MissingImage = "missing_image";
    public const string InvalidImage = "invalid_image";
    public const string TooLarge = "too_large";

    /// <summary>Only platform admins may change this.</summary>
    public const string PlatformOnly = "platform_only";

    /// <summary>A choice the platform has not made available to the centre (e.g. a design).</summary>
    public const string NotAllowed = "not_allowed";

    /// <summary>The signed-in person no longer has full access to the platform (changed meanwhile).</summary>
    public const string NotFullAdmin = "not_full_admin";

    /// <summary>The account may see the platform but not change anything.</summary>
    public const string ReadOnly = "read_only";

    /// <summary>A large surface lighter than the glare limit.</summary>
    public const string TooBright = "too_bright";

    /// <summary>The date or month falls in a closed month.</summary>
    public const string MonthClosed = "month_closed";
    public const string AlreadyClosed = "already_closed";

    /// <summary>Months are closed in order: only the month after the latest closed one.</summary>
    public const string NotNext = "not_next";

    /// <summary>Only the latest closed month can be reopened.</summary>
    public const string NotLast = "not_last";

    /// <summary>A payment reminder for a student who owes nothing up to this month.</summary>
    public const string NothingOwed = "nothing_owed";

    /// <summary>The family was reminded this month after the page that asks to remind it was read.</summary>
    public const string AlreadyReminded = "already_reminded";

    /// <summary>An opened reminder is undone within a minute, by the person who opened it.</summary>
    public const string UndoClosed = "undo_closed";

    /// <summary>An absence reminder for a student with no unexcused absence that month.</summary>
    public const string NoAbsences = "no_absences";

    /// <summary>Neither the guardian nor the student has a mobile number WhatsApp can reach.</summary>
    public const string NoMobile = "no_mobile";

    /// <summary>No active manager of the centre has a mobile WhatsApp can reach.</summary>
    public const string NoManagerMobile = "no_manager_mobile";

    /// <summary>The centre has no subscription period yet, so there is nothing to renew.</summary>
    public const string NoSubscription = "no_subscription";

    /// <summary>The private key is not the one customers' offline copies trust.</summary>
    public const string WrongKey = "wrong_key";

    /// <summary>Not an activation code signed with the seller's key.</summary>
    public const string InvalidCode = "invalid_code";

    /// <summary>The uploaded file is not the offline copy's ZIP.</summary>
    public const string InvalidPackage = "invalid_package";

    /// <summary>The uploaded copy holds a key, a log of codes or someone's data.</summary>
    public const string UnsafePackage = "unsafe_package";

    /// <summary>An uploaded file holds no rows.</summary>
    public const string Empty = "empty";

    /// <summary>An uploaded sheet lacks a column it needs (the field names which).</summary>
    public const string MissingColumn = "missing_column";

    /// <summary>The file sent to confirm is not the one that was previewed.</summary>
    public const string Changed = "changed";

    /// <summary>One of the chosen rows has errors and cannot be saved.</summary>
    public const string HasErrors = "has_errors";
}
