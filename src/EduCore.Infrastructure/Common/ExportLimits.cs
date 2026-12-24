namespace EduCore.Infrastructure.Common;

/// <summary>How much one list export may hold.</summary>
public static class ExportLimits
{
    /// <summary>
    /// The most rows one list export writes. A larger list is refused with a clear error, so
    /// nobody gets a file that silently stops part way.
    /// </summary>
    public const int MaxRows = 50_000;
}
