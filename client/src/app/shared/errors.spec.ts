import { HttpErrorResponse } from '@angular/common/http';
import { errorMessage, failureText, readApiFailure } from './errors';

describe('readApiFailure', () => {
  const failure = (status: number, error: unknown = null) =>
    readApiFailure(new HttpErrorResponse({ status, error }));

  it('returns field errors from a validation answer', () => {
    const result = failure(400, { errors: { name: ['required'], phone: ['invalid_phone'] } });
    expect(result.fields).toEqual({ name: ['required'], phone: ['invalid_phone'] });
    expect(result.general).toBeNull();
  });

  it('returns field errors from a conflict answer', () => {
    expect(failure(409, { errors: { name: ['duplicate'] } }).fields).toEqual({
      name: ['duplicate'],
    });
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
});
