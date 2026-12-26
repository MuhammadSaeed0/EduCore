import { HttpErrorResponse } from '@angular/common/http';
import { vi } from 'vitest';
import { errorMessage, failureText, platformAccountMessages, readApiFailure } from './errors';

describe('readApiFailure', () => {
  const failure = (status: number, error: unknown = null) =>
    readApiFailure(new HttpErrorResponse({ status, error }));

  it('returns field errors from a validation answer', () => {
    const result = failure(400, { errors: { name: ['required'], phone: ['invalid_phone'] } });
    expect(result.fields).toEqual({ name: ['required'], phone: ['invalid_phone'] });
    expect(result.general).toBeNull();
  });

  it('says there is no internet when the device itself is offline', () => {
    expect(failure(0).general).toContain('تعذر الاتصال بالخادم');
    const online = vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
    expect(failure(0).general).toContain('لا يوجد اتصال بالإنترنت');
    online.mockRestore();
  });

  it('returns field errors from a conflict answer', () => {
    expect(failure(409, { errors: { name: ['duplicate'] } }).fields).toEqual({
      name: ['duplicate'],
    });
  });

  it('shows the server’s own sentence when a limit is reached', () => {
    const result = failure(409, {
      code: 'limit_reached',
      message: 'وصلت للحد المسموح: ٢٠٠ طالب.',
      errors: { limit: ['limit_reached'] },
    });
    expect(result.general).toBe('وصلت للحد المسموح: ٢٠٠ طالب.');
    expect(result.fields).toEqual({});
  });

  it('shows the server’s own sentence when a permission is missing', () => {
    const message =
      'حسابك ليس له صلاحية «إلغاء إيصال». يستطيع مدير السنتر إضافتها لك من صفحة الحسابات.';
    expect(
      failure(403, { code: 'permission_denied', permission: 'void_receipts', message }).general,
    ).toBe(message);
  });

  it('tells a teacher whose account was turned off', () => {
    expect(failure(403, { code: 'no_teacher' }).general).toContain('حساب المدرس موقوف');
  });

  it('tells a view-only account that it can only look', () => {
    expect(failure(403, { code: 'read_only' }).general).toBe(
      'حسابك للمشاهدة فقط، فلا يمكنه تغيير أي شيء.',
    );
  });

  it('tells someone with a temporary password to choose their own', () => {
    expect(failure(403, { code: 'must_change_password' }).general).toContain('كلمة مرور خاصة بك');
    expect(errorMessage('same_password')).toContain('مختلفة');
  });

  it('gives a general message for other failures', () => {
    expect(failure(403).general).toContain('صلاحية');
    expect(failure(404).general).toContain('غير موجود');
    expect(failure(0).general).toContain('الاتصال');
    expect(failure(500).general).toContain('تعذر');
    expect(failure(400, { title: 'x' }).general).not.toBeNull();
  });

  it('has an Arabic message for every code the API uses', () => {
    for (const code of [
      'required',
      'too_long',
      'out_of_range',
      'invalid_phone',
      'not_found',
      'archived',
      'duplicate',
      'already_enrolled',
      'already_ended',
      'invalid_times',
      'too_many',
      'before_start',
    ]) {
      expect(errorMessage(code)).not.toBe('قيمة غير صحيحة.');
    }
  });

  it('turns any failure into one line for action buttons', () => {
    const conflict = new HttpErrorResponse({
      status: 409,
      error: { errors: { studentId: ['already_enrolled'] } },
    });
    expect(failureText(conflict)).toBe('الطالب مسجل بالفعل في هذه المجموعة.');
    expect(failureText(new HttpErrorResponse({ status: 0 }))).toContain('الاتصال');
  });

  it('words the platform accounts page’s conflicts in its own terms', () => {
    const conflict = (field: string, code: string) =>
      new HttpErrorResponse({ status: 409, error: { errors: { [field]: [code] } } });
    expect(failureText(conflict('level', 'not_owner'), platformAccountMessages)).toBe(
      'منح الصلاحية الكاملة وتغيير حسابات الصلاحية الكاملة لمالك المنصة فقط.',
    );
    expect(failureText(conflict('id', 'is_owner'), platformAccountMessages)).toBe(
      'حساب مالك المنصة لا يتغير من هنا.',
    );
    expect(failureText(conflict('id', 'has_records'), platformAccountMessages)).not.toBe(
      failureText(conflict('id', 'has_records')),
    );
    expect(failureText(conflict('id', 'not_full_admin'))).toContain('صلاحية كاملة');
  });
});
