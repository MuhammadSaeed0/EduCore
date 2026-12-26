import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { PlatformAccount } from '../../core/api/models';
import { ConfirmService } from '../../shared/confirm';
import { signInAs, type } from '../../testing/test-helpers';
import { PlatformAccountsPage } from './accounts.page';

const base = '/api/platform/accounts';

function account(id: number, level: PlatformAccount['level'], isActive = true): PlatformAccount {
  return {
    id,
    fullName: `حساب ${id}`,
    email: `user${id}@platform.test`,
    level,
    isActive,
    createdAtUtc: '2026-12-01T10:00:00Z',
  };
}

/** The signed-in test account is id 1. */
const ownerView = [
  account(1, 'owner'),
  account(2, 'full'),
  account(3, 'centres'),
  account(4, 'viewer', false),
];

describe('platform accounts page', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(list: PlatformAccount[] = ownerView) {
    const fixture = TestBed.createComponent(PlatformAccountsPage);
    fixture.detectChanges();
    http.expectOne(base).flush(list);
    await fixture.whenStable();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  const text = (el: Element | null) => el!.textContent!.replace(/\s+/g, ' ').trim();
  const row = (el: Element, id: number) => el.querySelector(`tr[data-account="${id}"]`)!;
  const button = (el: Element, label: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => text(b) === label)!;
  const radio = (el: Element, name: string, value: string) =>
    el.querySelector<HTMLInputElement>(`input[name="${name}"][value="${value}"]`)!;
  const submit = (form: Element) => form.dispatchEvent(new Event('submit'));

  function fillAdd(el: Element, name = 'سارة', email = 'sara@platform.test') {
    type(el.querySelector<HTMLInputElement>('#account-name')!, name);
    type(el.querySelector<HTMLInputElement>('#account-email')!, email);
    type(el.querySelector<HTMLInputElement>('#account-password')!, 'Temp-pass-2026');
  }

  it('lists the accounts with their levels, and offers the owner every change but their own', async () => {
    await signInAs('PlatformSuperAdmin');
    const { el } = await open();
    expect(
      Array.from(el.querySelectorAll('.accounts-list tbody tr')).map((r) =>
        Array.from(r.querySelectorAll('td'))
          .slice(0, 4)
          .map((td) => text(td)),
      ),
    ).toEqual([
      ['حساب 1 أنت', 'user1@platform.test', 'مالك المنصة', 'نشط'],
      ['حساب 2', 'user2@platform.test', 'صلاحية كاملة', 'نشط'],
      ['حساب 3', 'user3@platform.test', 'إدارة السناتر', 'نشط'],
      ['حساب 4', 'user4@platform.test', 'مشاهدة فقط', 'موقوف'],
    ]);
    expect(row(el, 1).querySelector('button')).toBeNull();
    expect(text(row(el, 1).querySelector('.why-not'))).toContain('صفحة تغيير كلمة المرور');
    for (const id of [2, 3, 4]) {
      expect(
        row(el, id).querySelectorAll('button.edit, button.toggle, button.reset, button.delete')
          .length,
      ).toBe(4);
    }
    expect(text(row(el, 4).querySelector('button.toggle'))).toBe('تفعيل');
    // The owner gives full access too; the new account is view-only unless chosen.
    expect(radio(el, 'add-level', 'full').disabled).toBe(false);
    expect(radio(el, 'add-level', 'viewer').checked).toBe(true);
  });

  it('keeps a full account off the owner, the other full accounts and full access', async () => {
    await signInAs('PlatformFull');
    const { el } = await open([
      account(5, 'owner'),
      account(1, 'full'),
      account(6, 'full'),
      account(3, 'centres'),
    ]);
    expect(text(row(el, 5).querySelector('.why-not'))).toBe('حساب مالك المنصة لا يتغير.');
    expect(text(row(el, 6).querySelector('.why-not'))).toBe('يغيّره مالك المنصة فقط.');
    expect(row(el, 5).querySelector('button')).toBeNull();
    expect(row(el, 6).querySelector('button')).toBeNull();
    expect(row(el, 3).querySelector('button.edit')).not.toBeNull();

    const full = radio(el, 'add-level', 'full');
    expect(full.disabled).toBe(true);
    expect(text(full.closest('label'))).toContain('يمنحها مالك المنصة فقط.');
    expect(radio(el, 'add-level', 'centres').disabled).toBe(false);
  });

  it('adds a view-only account by default, then reads the list again', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    fillAdd(el);
    submit(el.querySelector('form.add-account')!);

    const add = http.expectOne((r) => r.method === 'POST' && r.url === base);
    expect(add.request.body).toEqual({
      fullName: 'سارة',
      email: 'sara@platform.test',
      password: 'Temp-pass-2026',
      level: 'viewer',
    });
    add.flush({ ...account(7, 'viewer'), fullName: 'سارة' });
    http.expectOne(base).flush([...ownerView, { ...account(7, 'viewer'), fullName: 'سارة' }]);
    await fixture.whenStable();

    expect(text(el.querySelector('[role="status"]'))).toBe('تمت إضافة حساب سارة (مشاهدة فقط).');
    expect(row(el, 7)).not.toBeNull();
    expect(el.querySelector<HTMLInputElement>('#account-name')!.value).toBe('');
    expect(radio(el, 'add-level', 'viewer').checked).toBe(true);
  });

  it('asks for the name, e-mail and password before sending', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    submit(el.querySelector('form.add-account')!);
    await fixture.whenStable();
    expect(el.querySelectorAll('form.add-account .field-error').length).toBe(3);
    http.expectNone((r) => r.method === 'POST');
  });

  it('asks before giving full access, and sends nothing when the answer is no', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
    fillAdd(el, 'منى', 'mona@platform.test');
    radio(el, 'add-level', 'full').click();
    submit(el.querySelector('form.add-account')!);
    await fixture.whenStable();
    expect(ask).toHaveBeenCalledWith(
      expect.stringContaining('منح منى صلاحية كاملة'),
      'منح صلاحية كاملة',
    );
    http.expectNone((r) => r.method === 'POST');

    ask.mockResolvedValueOnce(true);
    submit(el.querySelector('form.add-account')!);
    await fixture.whenStable();
    const add = http.expectOne((r) => r.method === 'POST' && r.url === base);
    expect(add.request.body.level).toBe('full');
    add.flush({ ...account(8, 'full'), fullName: 'منى' });
    http.expectOne(base).flush(ownerView);
    await fixture.whenStable();
  });

  it('shows the server’s refusals under their fields, in the page’s own words', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    const form = el.querySelector('form.add-account')!;
    const refuse = async (errors: Record<string, string[]>) => {
      fillAdd(el);
      submit(form);
      http
        .expectOne((r) => r.method === 'POST' && r.url === base)
        .flush({ status: 409, errors }, { status: 409, statusText: 'Conflict' });
      await fixture.whenStable();
    };

    await refuse({ email: ['duplicate'] });
    expect(text(form.querySelector('.field-error'))).toBe('هذه القيمة مستخدمة بالفعل.');

    await refuse({ level: ['not_owner'] });
    expect(text(form.querySelector('.levels .field-error'))).toBe(
      'منح الصلاحية الكاملة وتغيير حسابات الصلاحية الكاملة لمالك المنصة فقط.',
    );

    await refuse({ id: ['not_full_admin'] });
    expect(form.querySelector('.field-error')).toBeNull();
    expect(text(form.querySelector('[role="alert"]'))).toContain('لم يعد لحسابك صلاحية كاملة');
  });

  it('edits an account, which never touches its password', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    button(row(el, 3), 'تعديل').click();
    await fixture.whenStable();

    const form = el.querySelector('form.edit-account')!;
    expect(el.querySelector<HTMLInputElement>('#edit-account-name')!.value).toBe('حساب 3');
    expect(el.querySelector<HTMLInputElement>('#edit-account-email')!.value).toBe(
      'user3@platform.test',
    );
    expect(form.querySelector('input[type=password]')).toBeNull();
    expect(radio(el, 'edit-level', 'centres').checked).toBe(true);
    type(el.querySelector<HTMLInputElement>('#edit-account-name')!, 'حساب ثلاثة');
    radio(el, 'edit-level', 'viewer').click();
    submit(form);
    await fixture.whenStable();

    const put = http.expectOne((r) => r.method === 'PUT' && r.url === `${base}/3`);
    expect(put.request.body).toEqual({
      fullName: 'حساب ثلاثة',
      email: 'user3@platform.test',
      level: 'viewer',
    });
    put.flush({ ...account(3, 'viewer'), fullName: 'حساب ثلاثة' });
    http.expectOne(base).flush(ownerView);
    await fixture.whenStable();
    expect(el.querySelector('form.edit-account')).toBeNull();
    expect(text(el.querySelector('[role="status"]'))).toBe('تم حفظ حساب حساب ثلاثة.');
  });

  it('resets a password after confirmation, and shows the temporary one once', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
    button(row(el, 3), 'إعادة تعيين كلمة المرور').click();
    await fixture.whenStable();
    expect(ask.mock.calls[0][0]).toContain('حساب 3');
    http.expectNone(`${base}/3/password`);

    ask.mockResolvedValue(true);
    button(row(el, 3), 'إعادة تعيين كلمة المرور').click();
    await fixture.whenStable();
    const post = http.expectOne(`${base}/3/password`);
    expect([post.request.method, post.request.body]).toEqual(['POST', null]);
    post.flush({ password: 'abcd-2345-efgh' });
    await fixture.whenStable();
    expect(text(el.querySelector('app-temporary-password h3'))).toContain('حساب 3');
    expect(text(el.querySelector('app-temporary-password code'))).toBe('abcd-2345-efgh');

    // Another account's form takes its place.
    button(row(el, 2), 'تعديل').click();
    await fixture.whenStable();
    expect(el.querySelector('app-temporary-password')).toBeNull();
    expect(el.textContent).not.toContain('abcd-2345-efgh');

    // A refusal is worded for the platform, and shows no password.
    button(row(el, 2), 'إعادة تعيين كلمة المرور').click();
    await fixture.whenStable();
    http
      .expectOne(`${base}/2/password`)
      .flush({ errors: { id: ['not_owner'] } }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();
    expect(text(el.querySelector('.accounts-list ~ [role="alert"]'))).toContain('لمالك المنصة فقط');
    expect(el.querySelector('app-temporary-password')).toBeNull();
  });

  it('stops an account after confirmation, and starts one again without asking', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);

    button(row(el, 3), 'إيقاف').click();
    await fixture.whenStable();
    expect(ask).toHaveBeenCalledTimes(1);
    const stop = http.expectOne((r) => r.method === 'PUT' && r.url === `${base}/3/active`);
    expect(stop.request.body).toEqual({ active: false });
    stop.flush(account(3, 'centres', false));
    http.expectOne(base).flush(ownerView);
    await fixture.whenStable();

    button(row(el, 4), 'تفعيل').click();
    await fixture.whenStable();
    expect(ask).toHaveBeenCalledTimes(1);
    const start = http.expectOne((r) => r.method === 'PUT' && r.url === `${base}/4/active`);
    expect(start.request.body).toEqual({ active: true });
    start.flush(account(4, 'viewer'));
    http.expectOne(base).flush(ownerView);
    await fixture.whenStable();
    expect(text(el.querySelector('[role="status"]'))).toBe('تم تفعيل حساب حساب 4.');
  });

  it('deletes an account only after confirmation, and says why one must stay', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
    button(row(el, 2), 'حذف').click();
    await fixture.whenStable();
    http.expectNone((r) => r.method === 'DELETE');

    ask.mockResolvedValue(true);
    button(row(el, 2), 'حذف').click();
    await fixture.whenStable();
    http
      .expectOne((r) => r.method === 'DELETE' && r.url === `${base}/2`)
      .flush(
        { status: 409, errors: { id: ['has_records'] } },
        { status: 409, statusText: 'Conflict' },
      );
    await fixture.whenStable();
    expect(text(el.querySelector('.accounts-list ~ [role="alert"]'))).toContain(
      'سجّل عمليات محفوظة على المنصة',
    );

    button(row(el, 2), 'حذف').click();
    await fixture.whenStable();
    http.expectOne((r) => r.method === 'DELETE' && r.url === `${base}/2`).flush(null);
    http.expectOne(base).flush(ownerView.filter((a) => a.id !== 2));
    await fixture.whenStable();
    expect(row(el, 2)).toBeNull();
    expect(text(el.querySelector('[role="status"]'))).toBe('تم حذف حساب حساب 2.');
  });

  it('counts a half-filled form as unsaved', async () => {
    await signInAs('PlatformSuperAdmin');
    const { fixture, el } = await open();
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(false);
    type(el.querySelector<HTMLInputElement>('#account-name')!, 'سارة');
    expect(fixture.componentInstance.hasUnsavedChanges()).toBe(true);
  });
});
