using System.Globalization;
using System.Text.Json;
using EduCore.Domain.Billing;
using EduCore.Domain.Expenses;
using EduCore.Domain.Payroll;
using EduCore.Infrastructure.Payroll;

namespace EduCore.Infrastructure.Exports;

/// <summary>The Arabic names the centre's pages show, for the same values in exported files.</summary>
public static class ExportNames
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Method(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => "نقدي",
        PaymentMethod.Wallet => "فودافون كاش أو محفظة",
        PaymentMethod.InstaPay => "إنستاباي",
        PaymentMethod.BankTransfer => "تحويل بنكي",
        _ => "طريقة أخرى",
    };

    public static string Category(ExpenseCategory category) => category switch
    {
        ExpenseCategory.Rent => "إيجار",
        ExpenseCategory.StaffSalaries => "رواتب الموظفين",
        ExpenseCategory.Utilities => "كهرباء ومياه وإنترنت",
        ExpenseCategory.Supplies => "أدوات ومستلزمات",
        ExpenseCategory.Marketing => "دعاية وإعلان",
        ExpenseCategory.Maintenance => "صيانة",
        _ => "أخرى",
    };

    /// <summary>A pay rule as the payroll page words it, e.g. "70% من المحصل".</summary>
    public static string Rule(PayRuleView? rule) => rule switch
    {
        null => "بدون قاعدة",
        { Kind: PayKind.Percentage } => $"{(rule.PercentBasisPoints ?? 0) / 100m:0.##}% من المحصل",
        { Kind: PayKind.PerSession } => $"{CsvSheet.Money(rule.AmountPiasters ?? 0)} ج.م عن كل حصة",
        _ => $"{CsvSheet.Money(rule.AmountPiasters ?? 0)} ج.م شهريًا",
    };

    public static string Action(string action) => Actions.TryGetValue(action, out var name) ? name : action;

    /// <summary>An entry's details (JSON) as "key: value" pairs, for reading in a spreadsheet.</summary>
    public static string Details(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return "";
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object ? Pairs(document.RootElement) : Value(document.RootElement);
        }
        catch (JsonException)
        {
            return json;
        }
    }

    /// <summary>An object's set values as "key: value" pairs; empty ones are left out.</summary>
    private static string Pairs(JsonElement value) => string.Join(
        "، ",
        value.EnumerateObject()
            .Where(p => p.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            .Select(p => $"{p.Name}: {Value(p.Value)}"));

    private static string Value(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "[" + Pairs(value) + "]",
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "نعم",
        JsonValueKind.False => "لا",
        JsonValueKind.Null => "",
        JsonValueKind.Array => string.Join(" / ", value.EnumerateArray().Select(Value)),
        _ => value.GetRawText(),
    };

    /// <summary>Every action the trail records, by the name the audit page shows (shared/audit.ts).</summary>
    public static IReadOnlyDictionary<string, string> Actions { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["payments.created"] = "تسجيل دفعة",
        ["payments.voided"] = "إلغاء دفعة",
        ["payments.refunded"] = "رد مبلغ من دفعة",
        ["payments.reminder_sent"] = "تذكير بالدفع على واتساب",
        ["charges.generated"] = "إنشاء اشتراكات الشهر",
        ["expenses.created"] = "تسجيل مصروف",
        ["expenses.voided"] = "إلغاء مصروف",
        ["exams.created"] = "إضافة امتحان",
        ["exams.updated"] = "تعديل امتحان",
        ["exams.deleted"] = "حذف امتحان",
        ["exams.results_saved"] = "تسجيل درجات امتحان",
        ["payroll.rule_set"] = "تعديل طريقة حساب مدرس",
        ["payroll.rule_change_cancelled"] = "إلغاء تغيير مقرر في طريقة حساب مدرس",
        ["payroll.payout_created"] = "صرف لمدرس",
        ["payroll.payout_voided"] = "إلغاء صرف لمدرس",
        ["charges.discount_set"] = "تعديل خصم",
        ["charges.sibling_discount_set"] = "تعديل خصم الإخوة",
        ["charges.sibling_discount_student_set"] = "خصم الإخوة لطالب",
        ["alerts.settings_set"] = "تعديل إعدادات التنبيهات",
        ["books.month_closed"] = "إقفال شهر",
        ["books.month_reopened"] = "إعادة فتح شهر",
        ["students.student_created"] = "إضافة طالب",
        ["students.student_updated"] = "تعديل بيانات طالب",
        ["students.student_archived"] = "أرشفة طالب",
        ["students.student_restored"] = "استعادة طالب",
        ["students.students_imported"] = "استيراد طلاب من ملف",
        ["students.teacher_created"] = "إضافة مدرس",
        ["students.group_created"] = "إضافة مجموعة",
        ["students.group_archived"] = "أرشفة مجموعة",
        ["students.group_restored"] = "استعادة مجموعة",
        ["students.enrolled"] = "تسجيل طالب في مجموعة",
        ["students.enrollment_ended"] = "إنهاء اشتراك طالب في مجموعة",
        ["students.waiting_added"] = "إضافة لقائمة الانتظار",
        ["students.waiting_removed"] = "حذف من قائمة الانتظار",
        ["students.attendance_saved"] = "تسجيل الحضور",
        ["students.attendance_scanned"] = "حضور بالكارت",
        ["students.session_cancelled"] = "إلغاء حصة",
        ["students.session_make_up_added"] = "إضافة حصة تعويضية",
        ["students.session_change_undone"] = "التراجع عن إلغاء أو تعويض حصة",
        ["students.absence_reminder_sent"] = "تذكير بالغياب على واتساب",
        ["students.report_link_created"] = "إرسال رابط تقرير شهري",
        ["students.report_link_revoked"] = "إيقاف رابط تقرير شهري",
        ["settings.feature_set"] = "تغيير ميزة",
        ["settings.password_changed"] = "تغيير كلمة المرور",
        ["settings.branding_set"] = "تعديل شكل السنتر",
        ["settings.reminder_template_set"] = "تعديل رسالة التذكير بالدفع",
        ["settings.logo_set"] = "رفع الشعار",
        ["settings.logo_removed"] = "حذف الشعار",
        ["settings.login_image_set"] = "رفع صورة صفحة الدخول",
        ["settings.login_image_removed"] = "حذف صورة صفحة الدخول",
        ["settings.staff_added"] = "إضافة حساب",
        ["settings.staff_updated"] = "تعديل بيانات حساب",
        ["settings.staff_removed"] = "حذف حساب",
        ["settings.staff_role_set"] = "تغيير صلاحية حساب",
        ["settings.staff_deactivated"] = "إيقاف حساب",
        ["settings.staff_reactivated"] = "تفعيل حساب",
        ["settings.staff_password_set"] = "إعادة تعيين كلمة مرور حساب",
        ["settings.staff_permissions_set"] = "تغيير صلاحيات موظف",
        ["settings.staff_master_set"] = "تغيير المدير الماستر",
        ["settings.staff_title_set"] = "تغيير وظيفة موظف",
        ["settings.staff_title_added"] = "إضافة وظيفة",
        ["settings.staff_title_updated"] = "تعديل وظيفة",
        ["settings.staff_title_removed"] = "حذف وظيفة",
        ["settings.teacher_account_added"] = "إضافة حساب مدرس",
        ["settings.teacher_account_removed"] = "حذف حساب مدرس",
        ["settings.teacher_account_deactivated"] = "إيقاف حساب مدرس",
        ["settings.teacher_account_reactivated"] = "تفعيل حساب مدرس",
        ["settings.teacher_account_password_set"] = "إعادة تعيين كلمة مرور مدرس",
        ["settings.teacher_account_phones_set"] = "إظهار أرقام الطلاب لمدرس",
        ["settings.data_exported"] = "تنزيل نسخة من بيانات السنتر",
        ["settings.list_exported"] = "تصدير قائمة إلى Excel",
        ["platform.centre_created"] = "إنشاء السنتر",
        ["platform.centre_updated"] = "تعديل بيانات السنتر",
        ["platform.status_set"] = "تغيير حالة السنتر",
        ["platform.plan_set"] = "تغيير الخطة",
        ["platform.domain_added"] = "إضافة نطاق",
        ["platform.domain_removed"] = "حذف نطاق",
        ["platform.domain_primary_set"] = "تعيين النطاق الأساسي",
        ["platform.manager_added"] = "إضافة مدير",
        ["platform.manager_updated"] = "تعديل بيانات مدير",
        ["platform.manager_password_set"] = "إعادة تعيين كلمة مرور مدير",
        ["platform.manager_deactivated"] = "إيقاف مدير",
        ["platform.manager_reactivated"] = "تفعيل مدير",
        ["platform.manager_removed"] = "حذف مدير",
        ["platform.manager_owner_set"] = "تغيير المدير الماستر الأساسي",
        ["platform.limit_set"] = "تغيير حد",
        ["platform.backup_taken"] = "نسخة احتياطية من المنصة",
        ["platform.billing_period_added"] = "إضافة فترة اشتراك",
        ["platform.billing_period_updated"] = "تعديل فترة اشتراك",
        ["platform.billing_period_removed"] = "حذف فترة اشتراك",
        ["platform.billing_payment_added"] = "تسجيل دفعة من السنتر",
        ["platform.billing_payment_removed"] = "حذف دفعة من السنتر",
        ["platform.billing_reminder_sent"] = "تذكير بتجديد الاشتراك",
        ["platform.billing_settings_set"] = "تعديل بيانات إيصالات السناتر ورسالة التجديد",
        ["platform.account_added"] = "إضافة حساب منصة",
        ["platform.account_updated"] = "تعديل حساب منصة",
        ["platform.account_password_set"] = "إعادة تعيين كلمة مرور حساب منصة",
        ["platform.account_deactivated"] = "إيقاف حساب منصة",
        ["platform.account_reactivated"] = "تفعيل حساب منصة",
        ["platform.account_removed"] = "حذف حساب منصة",
        ["platform.offline_key_set"] = "حفظ مفتاح أكواد النسخة الأوفلاين",
        ["platform.offline_key_removed"] = "حذف مفتاح أكواد النسخة الأوفلاين",
        ["platform.offline_code_made"] = "عمل كود تفعيل للنسخة الأوفلاين",
        ["platform.offline_codes_imported"] = "استيراد أكواد تفعيل النسخة الأوفلاين",
        ["platform.offline_package_set"] = "رفع ملف النسخة الأوفلاين",
    };
}
