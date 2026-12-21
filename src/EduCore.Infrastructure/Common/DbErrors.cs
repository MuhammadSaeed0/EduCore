using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Common;

internal static class DbErrors
{
    /// <summary>True when the save failed on a unique index (a concurrent duplicate).</summary>
    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    /// <summary>True when the save failed because other rows refer to the deleted one (a foreign key).</summary>
    public static bool IsReferenceViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 547 };

    /// <summary>
    /// True when a concurrent request got there first: a duplicate on a unique index, or a row that
    /// changed or disappeared since it was read (row version, or 0 rows affected by an update or delete).
    /// </summary>
    public static bool IsRace(Exception exception) =>
        exception is DbUpdateConcurrencyException
        || (exception is DbUpdateException update && IsUniqueViolation(update));
}
