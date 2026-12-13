using EduCore.Domain.Academics;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Academics;

/// <summary>
/// The starting lists of grades and subjects a new centre gets. The centre can rename,
/// reorder, archive or extend them afterwards. Used by every path that creates a centre.
/// </summary>
public static class CentreCatalogDefaults
{
    public static IReadOnlyList<string> Grades { get; } =
    [
        "الصف الأول الابتدائي",
        "الصف الثاني الابتدائي",
        "الصف الثالث الابتدائي",
        "الصف الرابع الابتدائي",
        "الصف الخامس الابتدائي",
        "الصف السادس الابتدائي",
        "الصف الأول الإعدادي",
        "الصف الثاني الإعدادي",
        "الصف الثالث الإعدادي",
        "الصف الأول الثانوي",
        "الصف الثاني الثانوي",
        "الصف الثالث الثانوي",
    ];

    public static IReadOnlyList<string> Subjects { get; } =
    [
        "اللغة العربية",
        "اللغة الإنجليزية",
        "اللغة الفرنسية",
        "الرياضيات",
        "العلوم",
        "الدراسات الاجتماعية",
        "الفيزياء",
        "الكيمياء",
        "الأحياء",
        "التاريخ",
        "الجغرافيا",
        "الفلسفة والمنطق",
        "علم النفس والاجتماع",
    ];

    /// <summary>
    /// Adds the default grades and subjects to the current centre (the one <paramref name="db"/>
    /// is bound to) when it has none yet. Safe to call more than once.
    /// </summary>
    public static async Task ProvisionAsync(EduCoreDbContext db, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (!await db.Grades.AnyAsync(cancellationToken))
        {
            db.Grades.AddRange(Grades.Select((name, i) => new Grade { Name = name, SortOrder = (i + 1) * 10 }));
        }

        if (!await db.Subjects.AnyAsync(cancellationToken))
        {
            db.Subjects.AddRange(Subjects.Select(name => new Subject { Name = name }));
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
