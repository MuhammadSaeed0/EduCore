import { HttpErrorResponse } from '@angular/common/http';

/** Field name → error codes, as returned by the API (camelCase field names). */
export type FieldErrors = Record<string, string[]>;

/** A view-only platform account tried a change (403 `read_only`). */
const readOnlyMessage = 'حسابك للمشاهدة فقط، فلا يمكنه تغيير أي شيء.';

const messages: Record<string, string> = {
  required: 'هذا الحقل مطلوب.',
  too_long: 'النص أطول من المسموح.',
  out_of_range: 'القيمة خارج النطاق المسموح.',
  invalid_phone: 'رقم الموبايل غير صحيح.',
  invalid_amount: 'اكتب المبلغ بالجنيه، بحد أقصى رقمين بعد العلامة العشرية.',
  not_found: 'العنصر المختار غير موجود.',
  archived: 'العنصر المختار مؤرشف.',
  duplicate: 'هذه القيمة مستخدمة بالفعل.',
  already_enrolled: 'الطالب مسجل بالفعل في هذه المجموعة.',
  already_ended: 'تم إنهاء هذا التسجيل من قبل.',
  group_full: 'المجموعة مكتملة، ولا يوجد فيها مكان حاليًا.',
  has_seats: 'المجموعة فيها مكان متاح، سجّل الطالب فيها مباشرة.',
  invalid_capacity: 'اكتب عددًا صحيحًا من 1 إلى 1000، أو اترك الخانة فارغة لو العدد مفتوح.',
  invalid_times: 'وقت النهاية لازم يكون بعد وقت البداية.',
  too_many: 'العدد أكبر من المسموح.',
  not_ready: 'أكمل الصفوف والمواد ومدرسًا ومجموعة بمواعيدها أولًا.',
  before_start: 'التاريخ قبل تاريخ البداية.',
  in_future: 'لا يمكن اختيار تاريخ لم يأت بعد.',
  not_enrolled: 'أحد الطلاب لم يكن في المجموعة في هذا اليوم.',
  duplicated: 'تم تكرار نفس العنصر أكثر من مرة.',
  not_scheduled: 'هذا اليوم ليس من مواعيد المجموعة.',
  already_meets:
    'المجموعة عندها حصة في هذا اليوم بالفعل. ألغِ حصة اليوم أولًا لو ستتغير إلى وقت آخر.',
  session_cancelled: 'حصة هذا اليوم ملغية، فلا يمكن تسجيل حضور فيها.',
  has_attendance: 'مسجل حضور لطلاب في هذا اليوم. امسح الحضور من كشف اليوم أولًا.',
  has_make_up: 'توجد حصة تعويضية في نفس اليوم. تراجع عن الحصة التعويضية أولًا.',
  wrong_student: 'أحد الاشتراكات المختارة يخص طالبًا آخر.',
  exceeds_remaining: 'المبلغ أكبر من الباقي على الاشتراك.',
  below_paid: 'لا يمكن أن يقل الاشتراك بعد الخصم عن المدفوع بالفعل.',
  already_voided: 'تم إلغاء هذا من قبل.',
  exceeds_paid: 'المبلغ أكبر من المتبقي من هذه الدفعة بعد ما رُد منها.',
  before_payment: 'تاريخ الرد قبل تاريخ الدفع.',
  has_refunds: 'تم رد مبلغ من هذا الإيصال، فلا يمكن إلغاؤه.',
  month_closed: 'هذا الشهر مقفول. يمكن للمدير إعادة فتحه من صفحة إقفال الشهور.',
  already_closed: 'هذا الشهر مقفول بالفعل.',
  not_next: 'تُقفل الشهور بالترتيب: أقفل الشهر التالي لآخر شهر مقفول.',
  not_last: 'يمكن إعادة فتح آخر شهر مقفول فقط.',
  below_scores: 'توجد درجات أعلى من الدرجة النهائية الجديدة.',
  busy: 'تم تعديل نفس البيانات في نفس اللحظة. حاول مرة أخرى.',
  not_in_plan: 'هذه الميزة غير متاحة في خطة السنتر.',
  invalid_slug: 'المعرّف يتكون من حروف إنجليزية صغيرة وأرقام وشرطة فقط.',
  invalid_host: 'اكتب اسم نطاق صحيح مثل alnoor.com، بدون http أو مسار.',
  reserved: 'هذا النطاق محجوز لإدارة المنصة.',
  is_primary: 'لا يمكن حذف النطاق الأساسي. اجعل نطاقًا آخر أساسيًا أولًا.',
  overlaps: 'هذه الفترة تتداخل مع فترة أخرى لنفس السنتر.',
  invalid_email: 'البريد الإلكتروني غير صحيح.',
  weak_password: 'كلمة المرور ضعيفة: 8 أحرف على الأقل، منها رقم واحد على الأقل.',
  wrong_password: 'كلمة المرور الحالية غير صحيحة.',
  same_password: 'اختر كلمة مرور مختلفة عن الحالية.',
  mismatch: 'كلمتا المرور غير متطابقتين.',
  invalid_color: 'اختر لونًا صحيحًا مثل #1f5fae.',
  low_contrast: 'اللون فاتح جدًا ولن يظهر بوضوح على الخلفية البيضاء. اختر لونًا أغمق.',
  too_bright: 'اللون فاتح جدًا ويُتعب العين على المساحات الكبيرة. اختر درجة أهدأ.',
  platform_only: 'هذا الإعداد تغيّره إدارة المنصة فقط.',
  not_allowed: 'هذا الاختيار غير متاح لسنترك حاليًا. تواصل مع إدارة المنصة لإتاحته.',
  missing_image: 'ارفع صورة صفحة الدخول أولًا.',
  invalid_image: 'الصورة لازم تكون PNG أو JPEG أو WebP.',
  too_large: 'حجم الملف أكبر من المسموح.',
  self: 'لا يمكنك تغيير حسابك من هنا. لتغيير كلمة مرورك استخدم صفحة كلمة المرور.',
  has_records:
    'هذا الحساب سجّل عمليات محفوظة في السنتر، مثل المدفوعات أو الإعدادات، فلا يمكن حذفه. يمكنك إيقافه بدلًا من ذلك.',
  limit_reached: 'وصلت للحد المسموح لهذا العنصر في خطة السنتر.',
  is_manager: 'المدير له كل الصلاحيات، فلا تتغير صلاحياته.',
  not_manager: 'لم يعد حسابك حساب مدير نشط في السنتر، فلا يمكنك تعديل الحسابات.',
  not_master: 'إضافة المديرين وتغييرهم للمدير الماستر فقط.',
  not_owner: 'هذا التغيير للمدير الماستر الأساسي فقط.',
  is_owner: 'حساب المدير الماستر الأساسي لا يتغير من هنا.',
  is_employee: 'هذا الحساب حساب موظف، فاجعله مديرًا أولًا.',
  not_full_admin: 'لم يعد لحسابك صلاحية كاملة على المنصة، فلا يمكنك تعديل حساباتها.',
  read_only: readOnlyMessage,
  nothing_owed: 'لا يوجد على الطالب مبلغ مستحق حتى هذا الشهر.',
  already_reminded: 'زميل لك فتح واتساب لولي الأمر هذا قبلك، فلم يتكرر التذكير.',
  undo_closed: 'انتهت مهلة التراجع: التراجع متاح لمدة دقيقة لمن فتح التذكير.',
  no_absences: 'لا يوجد على الطالب غياب بدون عذر في هذا الشهر.',
  no_mobile: 'لا يوجد رقم موبايل لولي الأمر أو للطالب يصلح لواتساب.',
  no_subscription: 'لا توجد فترة اشتراك مسجلة لهذا السنتر بعد.',
  no_manager_mobile:
    'لا يوجد لأي مدير نشط في السنتر رقم موبايل يصلح لواتساب. أضف الرقم من تبويب "المديرون".',
  wrong_key: 'هذا الملف ليس مفتاح البيع الذي تعرفه النسخ المباعة.',
  invalid_code: 'كود التفعيل غير صحيح.',
  invalid_device: 'رقم الجهاز ناقص أو فيه حرف خطأ. اكتبه كما يظهر عند العميل: 16 حرفًا ورقمًا.',
  invalid_package: 'هذا ليس ملف النسخة الأوفلاين. ارفع ملف ZIP الذي يصنعه أمر تجهيز النسخة.',
  unsafe_package: 'لم يُرفع الملف لأن بداخله مفتاحًا أو بيانات لا يصح أن تصل للعملاء.',
};

/**
 * The same codes on the platform's accounts page, where the owner is the platform's and the records
 * are the platform's (see {@link errorMessage}).
 */
export const platformAccountMessages: Readonly<Record<string, string>> = {
  not_owner: 'منح الصلاحية الكاملة وتغيير حسابات الصلاحية الكاملة لمالك المنصة فقط.',
  is_owner: 'حساب مالك المنصة لا يتغير من هنا.',
  has_records:
    'هذا الحساب سجّل عمليات محفوظة على المنصة، مثل تغيير مميزات سنتر أو تسجيل دفعة، فلا يمكن حذفه. يمكنك إيقافه بدلًا من ذلك.',
};

export function errorMessage(code: string): string {
  return messages[code] ?? 'قيمة غير صحيحة.';
}

export interface ApiFailure {
  /** Messages for specific fields. */
  fields: FieldErrors;
  /** A message for the whole form, when the failure is not about one field. */
  general: string | null;
}

/** Turns an HTTP failure into field errors and/or one general message in Arabic. */
export function readApiFailure(error: unknown): ApiFailure {
  if (!(error instanceof HttpErrorResponse)) {
    return { fields: {}, general: 'حدث خطأ غير متوقع.' };
  }

  const body = error.error as { errors?: FieldErrors; code?: string; message?: string } | null;
  if (error.status === 409 && body?.code === 'limit_reached' && body.message) {
    // The server writes the whole sentence, with the limit and the unit.
    return { fields: {}, general: body.message };
  }
  if (
    (error.status === 400 || error.status === 409) &&
    body?.errors &&
    Object.keys(body.errors).length > 0
  ) {
    return { fields: body.errors, general: null };
  }

  switch (error.status) {
    case 0:
      if (!navigator.onLine) {
        return {
          fields: {},
          general: 'لا يوجد اتصال بالإنترنت، ولم يكتمل الطلب. حاول مرة أخرى بعد عودة الاتصال.',
        };
      }
      return { fields: {}, general: 'تعذر الاتصال بالخادم. حاول مرة أخرى.' };
    case 403:
      if (body?.code === 'read_only') {
        return { fields: {}, general: readOnlyMessage };
      }
      if (body?.code === 'must_change_password') {
        return { fields: {}, general: 'كلمة مرورك مؤقتة. اختر كلمة مرور خاصة بك أولًا.' };
      }
      if (body?.code === 'permission_denied' && body.message) {
        // The server names the missing permission and who can give it.
        return { fields: {}, general: body.message };
      }
      if (body?.code === 'no_teacher') {
        // A teacher's account turned off, or the teacher archived, while signed in.
        return { fields: {}, general: 'حساب المدرس موقوف حاليًا. تواصل مع إدارة السنتر.' };
      }
      return body?.code === 'feature_disabled'
        ? { fields: {}, general: 'هذه الميزة غير مفعلة لهذا السنتر.' }
        : { fields: {}, general: 'ليس لديك صلاحية لتنفيذ هذا الإجراء.' };
    case 404:
      return { fields: {}, general: 'العنصر غير موجود. ربما تم حذفه أو لا يخص هذا السنتر.' };
    case 429:
      return {
        fields: {},
        general: 'تم الوصول للحد المسموح به خلال هذه الساعة. حاول مرة أخرى لاحقًا.',
      };
    default:
      return { fields: {}, general: 'تعذر حفظ البيانات. حاول مرة أخرى.' };
  }
}

/**
 * One line for a failure shown outside a form (e.g. next to an action button). `overrides` words
 * some codes for the page (see {@link platformAccountMessages}).
 */
export function failureText(
  error: unknown,
  overrides: Readonly<Record<string, string>> = {},
): string {
  const failure = readApiFailure(error);
  const fieldMessages = Object.values(failure.fields)
    .flat()
    .map((code) => overrides[code] ?? errorMessage(code));
  return failure.general ?? fieldMessages.join(' ');
}
