import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { TeacherAccount } from '../../core/api/teachers.api';
import { ConfirmService } from '../../shared/confirm';
import { useCentre } from '../../testing/centre';
import { signInAs, type } from '../../testing/test-helpers';
import { TeachersPage } from './teachers.page';

describe('TeachersPage', () => {
  let http: HttpTestingController;
  const teachers = [
    { id: 1, fullName: 'أحمد علي', phone: '01011111111', notes: null, isActive: true },
    { id: 2, fullName: 'منى حسن', phone: '01222222222', notes: 'رياضيات', isActive: true },
  ];

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(role: 'Manager' | 'Employee'): Promise<HTMLElement> {
    await signInAs(role);
    const fixture = TestBed.createComponent(TeachersPage);
    fixture.detectChanges();
    http.expectOne('/api/teachers').flush(teachers);
    await fixture.whenStable();
    current = fixture;
    return fixture.nativeElement as HTMLElement;
  }

  let current: ReturnType<typeof TestBed.createComponent<TeachersPage>>;
  const settle = async () => {
    await current.whenStable();
    current.detectChanges();
  };

  const buttons = (el: HTMLElement) =>
    Array.from(el.querySelectorAll('button')).map((b) => b.textContent!.trim());

  it('lets employees view teachers but not change them', async () => {
    const el = await render('Employee');
    expect(el.querySelectorAll('tbody tr')).toHaveLength(2);
    expect(buttons(el)).not.toContain('مدرس جديد');
    expect(buttons(el)).not.toContain('تعديل');
  });

  it('has no sign-in accounts when the plan does not have them', async () => {
    useCentre(['billing']);
    const el = await render('Manager');
    expect(buttons(el)).toContain('تعديل');
    expect(buttons(el)).not.toContain('الحساب');
  });

  it('lets managers add teachers', async () => {
    const el = await render('Manager');
    expect(buttons(el)).toContain('مدرس جديد');
  });

  it('searches by name and by phone, including Arabic digits', async () => {
    const el = await render('Employee');
    const search = el.querySelector<HTMLInputElement>('input[type=search]')!;
    const names = () =>
      Array.from(el.querySelectorAll('tbody tr td:first-child')).map((td) => td.textContent);

    type(search, 'منى');
    TestBed.tick();
    expect(names()).toEqual(['منى حسن']);

    type(search, '٠١٠١');
    TestBed.tick();
    expect(names()).toEqual(['أحمد علي']);
  });

  it('finds a teacher by any part of the phone, however it is typed', async () => {
    const el = await render('Employee');
    const search = el.querySelector<HTMLInputElement>('input[type=search]')!;
    const names = () =>
      Array.from(el.querySelectorAll('tbody tr td:first-child')).map((td) => td.textContent);

    for (const term of ['222', '0122 2222', '0122-222', '+20 122', '00201222222222']) {
      type(search, term);
      TestBed.tick();
      expect(names(), term).toEqual(['منى حسن']);
    }

    type(search, '333');
    TestBed.tick();
    expect(names()).toEqual(['لا يوجد مدرسون.']);
  });

  describe('teacher account', () => {
    const none: TeacherAccount = {
      teacherId: 1,
      exists: false,
      email: null,
      phone: null,
      isActive: false,
      showStudentPhones: false,
    };
    const made: TeacherAccount = {
      ...none,
      exists: true,
      phone: '01000000009',
      isActive: true,
    };

    const button = (el: HTMLElement, text: string) =>
      Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text)!;

    async function openAccount(account: TeacherAccount): Promise<HTMLElement> {
      const el = await render('Manager');
      button(el, 'الحساب').click();
      await settle();
      http.expectOne('/api/teachers/1/account').flush(account);
      await settle();
      return el;
    }

    it('is run by managers only', async () => {
      expect(buttons(await render('Employee'))).not.toContain('الحساب');
    });

    it('makes an account with a phone, a password and the phone-number choice', async () => {
      const el = await openAccount(none);
      expect(el.querySelector('#account-title')!.textContent).toContain('أحمد علي');

      button(el, 'إنشاء الحساب').click();
      await settle();
      // Needs a phone or an email, and a password, before anything is sent.
      expect(el.querySelector('.teacher-account')!.textContent).toContain('هذا الحقل مطلوب');

      type(el.querySelector<HTMLInputElement>('#account-phone')!, ' 01000000009 ');
      type(el.querySelector<HTMLInputElement>('#account-password')!, 'Teach-pass-1');
      const phones = el.querySelector<HTMLInputElement>('.teacher-account input[type=checkbox]')!;
      phones.checked = true;
      phones.dispatchEvent(new Event('change'));
      button(el, 'إنشاء الحساب').click();
      await settle();

      const create = http.expectOne({ method: 'POST', url: '/api/teachers/1/account' });
      expect(create.request.body).toEqual({
        phone: '01000000009',
        email: null,
        password: 'Teach-pass-1',
        showStudentPhones: true,
      });
      create.flush({ ...made, showStudentPhones: true });
      await settle();
      expect(el.querySelector('.teacher-account .status.success')!.textContent).toContain(
        'تم إنشاء الحساب',
      );
      expect(el.querySelector('.teacher-account dd')!.textContent).toBe('01000000009');
    });

    it('says why a weak password is refused', async () => {
      const el = await openAccount(none);
      type(el.querySelector<HTMLInputElement>('#account-phone')!, '01000000009');
      type(el.querySelector<HTMLInputElement>('#account-password')!, 'short');
      button(el, 'إنشاء الحساب').click();
      await settle();
      http
        .expectOne({ method: 'POST', url: '/api/teachers/1/account' })
        .flush(
          { errors: { password: ['weak_password'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      await settle();
      expect(el.querySelector('.teacher-account')!.textContent).toContain('كلمة المرور ضعيفة');
    });

    it('turns phone numbers on, resets the password, and turns the account off, asking first', async () => {
      const el = await openAccount(made);
      const phones = el.querySelector<HTMLInputElement>('.teacher-account input[type=checkbox]')!;
      phones.checked = true;
      phones.dispatchEvent(new Event('change'));
      await settle();
      const setPhones = http.expectOne('/api/teachers/1/account/phones');
      expect(setPhones.request.body).toEqual({ showStudentPhones: true });
      setPhones.flush({ ...made, showStudentPhones: true });
      await settle();

      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
      button(el, 'إعادة تعيين كلمة المرور').click();
      await settle();
      expect(ask.mock.calls[0][0]).toContain('أحمد علي');
      http.expectNone('/api/teachers/1/account/password');

      ask.mockResolvedValueOnce(true);
      button(el, 'إعادة تعيين كلمة المرور').click();
      await settle();
      const reset = http.expectOne('/api/teachers/1/account/password');
      expect([reset.request.method, reset.request.body]).toEqual(['POST', null]);
      reset.flush({ password: 'abcd-2345-efgh' });
      await settle();
      expect(el.querySelector('app-temporary-password h3')!.textContent).toContain('أحمد علي');
      expect(el.querySelector('app-temporary-password code')!.textContent!.trim()).toBe(
        'abcd-2345-efgh',
      );
      // The account's own details are still there.
      expect(el.querySelector('.teacher-account dd')!.textContent).toBe('01000000009');

      ask.mockResolvedValueOnce(false);
      button(el, 'إيقاف الحساب').click();
      await settle();
      expect(ask).toHaveBeenCalled();
      http.expectNone('/api/teachers/1/account/active');

      ask.mockResolvedValueOnce(true);
      button(el, 'إيقاف الحساب').click();
      await settle();
      const off = http.expectOne('/api/teachers/1/account/active');
      expect(off.request.body).toEqual({ active: false });
      expect(el.querySelector('app-temporary-password')).toBeNull();
      off.flush({ ...made, isActive: false });
      await settle();
      expect(button(el, 'تفعيل الحساب')).toBeTruthy();
    });

    it('drops a temporary password when another teacher is opened', async () => {
      const el = await openAccount(made);
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(true);
      button(el, 'إعادة تعيين كلمة المرور').click();
      await settle();
      http.expectOne('/api/teachers/1/account/password').flush({ password: 'abcd-2345-efgh' });
      await settle();

      Array.from(el.querySelectorAll('button'))
        .filter((b) => b.textContent!.trim() === 'الحساب')[1]
        .click();
      await settle();
      expect(el.textContent).not.toContain('abcd-2345-efgh');
      http.expectOne('/api/teachers/2/account').flush({ ...made, teacherId: 2 });
      await settle();
      expect(el.querySelector('app-temporary-password')).toBeNull();
    });

    it('says why an account that recorded something cannot be deleted', async () => {
      const el = await openAccount(made);
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(true);
      button(el, 'حذف الحساب').click();
      await settle();
      http
        .expectOne({ method: 'DELETE', url: '/api/teachers/1/account' })
        .flush({ errors: { id: ['has_records'] } }, { status: 409, statusText: 'Conflict' });
      await settle();
      expect(el.querySelector('.teacher-account .status.error')!.textContent).toContain(
        'يمكنك إيقافه',
      );
    });
  });
});
