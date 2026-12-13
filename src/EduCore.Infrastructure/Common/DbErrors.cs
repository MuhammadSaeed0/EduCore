using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Common;

internal static class DbErrors
{
    /// <summary>True when the save failed on a unique index (a concurrent duplicate).</summary>
    public static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
