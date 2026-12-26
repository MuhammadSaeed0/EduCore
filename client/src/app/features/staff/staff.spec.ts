import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  CanActivateFn,
  RouterStateSnapshot,
  UrlTree,
  provideRouter,
} from '@angular/router';
import { Observable, firstValueFrom, isObservable } from 'rxjs';
import { routes } from '../../app.routes';
import { RouterTestingHarness } from '@angular/router/testing';
import { AuditItem, StaffTitle, StaffUser } from '../../core/api/models';
import { auditActionName, describeAudit } from '../../shared/audit';
import { ConfirmService } from '../../shared/confirm';
import { useCentre } from '../../testing/centre';
import { choose, signInAs, type } from '../../testing/test-helpers';
import { StaffPage } from './staff.page';
import { frontDesk, permissionList } from '../../core/permissions';

const staff: StaffUser[] = [
  // Id 1 is the signed-in manager (see signInAs).
  {
    id: 1,
    fullName: 'Test Manager',
    email: 'manager@alnoor.test',
    phone: null,
    role: 'Manager',
    isActive: true,
    permissions: permissionList.map((p) => p.key),
    level: 'owner',
  },
  {
    id: 2,
    fullName: 'منى السيد',
    email: null,
    phone: '01000000002',
    role: 'Employee',
    isActive: true,
    permissions: [...frontDesk],
  },
  {
    id: 3,
    fullName: 'كريم عادل',
    email: null,
    phone: '01000000003',
    role: 'Employee',
    isActive: false,
    permissions: [],
  },
];

describe('staff page', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'staff', component: StaffPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(
    level: 'owner' | 'master' | 'manager' = 'owner',
    users: StaffUser[] = staff,
    titles: StaffTitle[] = [],
  ) {
    await signInAs('Manager', undefined, level);
    const harness = await RouterTestingHarness.create('/staff');
    http.expectOne('/api/users').flush(users);
    http.expectOne('/api/staff-titles').flush(titles);
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  const row = (el: Element, id: number) => el.querySelector(`tr[data-user="${id}"]`)!;
  const cells = (el: Element, id: number) =>
    Array.from(row(el, id).querySelectorAll('td'))
      .slice(0, 4)
      .map((c) => c.textContent!.trim().replace(/\s+/g, ' '));
  const button = (el: Element, id: number, cls: string) =>
    row(el, id).querySelector<HTMLButtonElement>(`button.${cls}`);
  const text = (el: Element, selector: string) => el.querySelector(selector)?.textContent?.trim();

  it('lists the accounts, with no actions on your own', async () => {
    const { el } = await open();
    expect(cells(el, 1)).toEqual([
      'Test Manager أنت',
      'manager@alnoor.test',
      'المدير الماستر الأساسي',
      'نشط',
    ]);
    expect(cells(el, 2)).toEqual(['منى السيد', '01000000002', 'موظف 4 صلاحيات', 'نشط']);
    expect(cells(el, 3)[2]).toBe('موظف بدون صلاحيات إضافية');
    expect(cells(el, 3)[3]).toBe('موقوف');
    // Managers have everything: no permissions to choose.
    expect(button(el, 2, 'permissions')).not.toBeNull();
    expect(row(el, 3).classList).toContain('inactive');
    expect(row(el, 1).querySelector('button')).toBeNull();
    expect(button(el, 2, 'role')!.textContent!.trim()).toBe('اجعله مديرًا');
    expect(button(el, 2, 'active')!.textContent!.trim()).toBe('إيقاف');
    expect(button(el, 3, 'active')!.textContent!.trim()).toBe('تفعيل');
  });

  it('adds an account with a temporary password', async () => {
    const { harness, el } = await open();
    const submit = () =>
      el
        .querySelector<HTMLButtonElement>('section[aria-labelledby=add-title] button[type=submit]')!
        .click();

    // Checked before sending: a name, a way to sign in and a password.
    submit();
    await harness.fixture.whenStable();
    http.expectNone('/api/users');
    expect(text(el, '#staff-name + app-field-errors')).toBe('هذا الحقل مطلوب.');
    expect(text(el, '#staff-email + app-field-errors')).toBe('هذا الحقل مطلوب.');
    expect(text(el, '#staff-password + app-field-errors')).toBe('هذا الحقل مطلوب.');

    type(el.querySelector<HTMLInputElement>('#staff-name')!, '  سارة محمد  ');
    type(el.querySelector<HTMLInputElement>('#staff-phone')!, ' 01000000004 ');
    choose(el.querySelector<HTMLSelectElement>('#staff-role')!, 'مدير');
    type(el.querySelector<HTMLInputElement>('#staff-password')!, 'Temp-pass-1');
    submit();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/users');
    expect(post.request.body).toEqual({
      fullName: 'سارة محمد',
      email: null,
      phone: '01000000004',
      role: 'Manager',
      password: 'Temp-pass-1',
    });

    // The server's own checks show under their fields.
    post.flush(
      { errors: { phone: ['duplicate'], password: ['weak_password'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await harness.fixture.whenStable();
    expect(text(el, '#staff-phone + app-field-errors')).toBe('هذه القيمة مستخدمة بالفعل.');
    expect(text(el, '#staff-password + app-field-errors')).toContain('كلمة المرور ضعيفة');

    submit();
    http
      .expectOne((r) => r.method === 'POST' && r.url === '/api/users')
      .flush({
        id: 4,
        fullName: 'سارة محمد',
        email: null,
        phone: '01000000004',
        role: 'Manager',
        isActive: true,
      });
    http.expectOne('/api/users').flush(staff);
    await harness.fixture.whenStable();
    expect(text(el, '[role=status]')).toBe('تمت إضافة سارة محمد.');
    expect(el.querySelector<HTMLInputElement>('#staff-name')!.value).toBe('');
    expect(el.querySelector<HTMLSelectElement>('#staff-role')!.value).toBe('Employee');
  });

  it('changes a role, and shows why the server refused', async () => {
    const { harness, el } = await open();
    button(el, 2, 'role')!.click();
    const put = http.expectOne('/api/users/2/role');
    expect([put.request.method, put.request.body]).toEqual(['PUT', { role: 'Manager' }]);
    put.flush({ ...staff[1], role: 'Manager' });
    http.expectOne('/api/users').flush(staff);
    await harness.fixture.whenStable();
    expect(text(el, '[role=status]')).toBe('أصبح منى السيد مدير.');

    button(el, 2, 'role')!.click();
    http
      .expectOne('/api/users/2/role')
      .flush({ errors: { id: ['self'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();
    expect(text(el, '[role=alert]')).toBe(
      'لا يمكنك تغيير حسابك من هنا. لتغيير كلمة مرورك استخدم صفحة كلمة المرور.',
    );
  });

  it('deactivates only after confirming, and reactivates directly', async () => {
    const { harness, el } = await open();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
    button(el, 2, 'active')!.click();
    await harness.fixture.whenStable();
    expect(ask.mock.calls[0][0]).toContain('منى السيد');
    http.expectNone('/api/users/2/active');

    ask.mockResolvedValueOnce(true);
    button(el, 2, 'active')!.click();
    await harness.fixture.whenStable();
    const off = http.expectOne('/api/users/2/active');
    expect([off.request.method, off.request.body]).toEqual(['PUT', { active: false }]);
    off.flush({ ...staff[1], isActive: false });
    http.expectOne('/api/users').flush(staff);
    await harness.fixture.whenStable();
    expect(text(el, '[role=status]')).toBe('تم إيقاف حساب منى السيد.');

    ask.mockClear();
    button(el, 3, 'active')!.click();
    await harness.fixture.whenStable();
    expect(ask).not.toHaveBeenCalled();
    http.expectOne('/api/users/3/active').flush({ ...staff[2], isActive: true });
    http.expectOne('/api/users').flush(staff);
    await harness.fixture.whenStable();
    expect(text(el, '[role=status]')).toBe('تم تفعيل حساب كريم عادل.');
  });

  it('edits an account, keeping what the server refused', async () => {
    const { harness, el } = await open();
    button(el, 2, 'edit')!.click();
    await harness.fixture.whenStable();
    const input = (id: string) => el.querySelector<HTMLInputElement>(id)!;
    const submit = () =>
      el.querySelector<HTMLFormElement>('form.edit')!.dispatchEvent(new Event('submit'));
    expect(text(el, 'form.edit h3')).toBe('تعديل بيانات منى السيد');
    expect(['#edit-name', '#edit-email', '#edit-phone'].map((id) => input(id).value)).toEqual([
      'منى السيد',
      '',
      '01000000002',
    ]);

    type(input('#edit-name'), ' ');
    type(input('#edit-phone'), '');
    submit();
    await harness.fixture.whenStable();
    http.expectNone('/api/users/2');
    expect(text(el, '#edit-name + app-field-errors')).toBe('هذا الحقل مطلوب.');
    expect(text(el, '#edit-email + app-field-errors')).toBe('هذا الحقل مطلوب.');

    type(input('#edit-name'), ' منى علي ');
    type(input('#edit-email'), 'manager@alnoor.test');
    submit();
    const put = http.expectOne('/api/users/2');
    expect([put.request.method, put.request.body]).toEqual([
      'PUT',
      { fullName: 'منى علي', email: 'manager@alnoor.test', phone: null },
    ]);
    put.flush({ errors: { email: ['duplicate'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    expect(text(el, '#edit-email + app-field-errors')).toBe('هذه القيمة مستخدمة بالفعل.');

    type(input('#edit-email'), 'mona@alnoor.test');
    submit();
    http.expectOne('/api/users/2').flush({ ...staff[1], fullName: 'منى علي' });
    http.expectOne('/api/users').flush(staff);
    await harness.fixture.whenStable();
    expect(el.querySelector('form.edit')).toBeNull();
    expect(text(el, '[role=status]')).toBe('تم حفظ بيانات منى علي.');

    // Only one form is open at a time.
    button(el, 2, 'edit')!.click();
    await harness.fixture.whenStable();
    button(el, 3, 'permissions')!.click();
    await harness.fixture.whenStable();
    expect(el.querySelector('form.edit')).toBeNull();
    expect(el.querySelector('form.permissions')).not.toBeNull();
  });

  it('deletes only after confirming, and says why an account must stay', async () => {
    const { harness, el } = await open();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
    button(el, 2, 'danger')!.click();
    await harness.fixture.whenStable();
    expect(ask.mock.calls[0][0]).toContain('منى السيد');
    http.expectNone('/api/users/2');

    ask.mockResolvedValue(true);
    button(el, 2, 'danger')!.click();
    await harness.fixture.whenStable();
    http
      .expectOne((r) => r.method === 'DELETE' && r.url === '/api/users/2')
      .flush({ errors: { id: ['has_records'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();
    expect(text(el, '[role=alert]')).toContain('يمكنك إيقافه');

    button(el, 2, 'danger')!.click();
    await harness.fixture.whenStable();
    http.expectOne((r) => r.method === 'DELETE' && r.url === '/api/users/2').flush(staff[1]);
    http.expectOne('/api/users').flush([staff[0], staff[2]]);
    await harness.fixture.whenStable();
    expect(el.querySelector('tr[data-user="2"]')).toBeNull();
    expect(text(el, '[role=status]')).toBe('تم حذف حساب منى السيد.');
  });

  it('chooses what an employee may do', async () => {
    const { harness, el } = await open();
    const box = (key: string) =>
      el.querySelector<HTMLInputElement>(`form.permissions input[data-permission="${key}"]`)!;
    const checked = () =>
      Array.from(el.querySelectorAll<HTMLInputElement>('form.permissions input:checked')).map(
        (i) => i.dataset['permission'],
      );

    button(el, 2, 'permissions')!.click();
    await harness.fixture.whenStable();
    expect(text(el, 'form.permissions h3')).toBe('صلاحيات منى السيد');
    expect(el.querySelectorAll('form.permissions input[type=checkbox]').length).toBe(10);
    expect(checked()).toEqual(['payments', 'attendance', 'exams', 'students']);
    expect(document.activeElement).toBe(box('payments'));
    expect(box('expenses').closest('label')!.textContent).toContain(
      'يشوف المصروفات ويسجلها ويلغيها',
    );

    // Take exams away, give receipts and the audit log; sent in the list's order.
    box('exams').click();
    box('audit_log').click();
    box('void_receipts').click();
    await harness.fixture.whenStable();
    el.querySelector<HTMLFormElement>('form.permissions')!.dispatchEvent(new Event('submit'));
    const put = http.expectOne('/api/users/2/permissions');
    expect([put.request.method, put.request.body]).toEqual([
      'PUT',
      { permissions: ['payments', 'void_receipts', 'attendance', 'students', 'audit_log'] },
    ]);
    put.flush({ ...staff[1], permissions: put.request.body.permissions });
    http.expectOne('/api/users').flush(staff);
    await harness.fixture.whenStable();
    expect(el.querySelector('form.permissions')).toBeNull();
    expect(text(el, '[role=status]')).toBe('تم حفظ صلاحيات منى السيد.');

    // "Front desk only" puts back the four a new employee gets.
    button(el, 3, 'permissions')!.click();
    await harness.fixture.whenStable();
    expect(checked()).toEqual([]);
    el.querySelector<HTMLButtonElement>('form.permissions .actions button.secondary')!.click();
    await harness.fixture.whenStable();
    expect(checked()).toEqual(['payments', 'attendance', 'exams', 'students']);

    // A refusal (the account became a manager meanwhile) is said, and the form stays.
    el.querySelector<HTMLFormElement>('form.permissions')!.dispatchEvent(new Event('submit'));
    http
      .expectOne('/api/users/3/permissions')
      .flush({ errors: { id: ['is_manager'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();
    expect(text(el, '[role=alert]')).toBe('المدير له كل الصلاحيات، فلا تتغير صلاحياته.');
    expect(el.querySelector('form.permissions')).not.toBeNull();
  });

  describe('resetting a password', () => {
    const panel = (el: Element) => el.querySelector('app-temporary-password');

    async function reset(password = 'abcd-2345-efgh') {
      const { harness, el } = await open();
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      button(el, 2, 'password')!.click();
      await harness.fixture.whenStable();
      const post = http.expectOne('/api/users/2/password');
      expect([post.request.method, post.request.body]).toEqual(['POST', null]);
      post.flush({ password });
      await harness.fixture.whenStable();
      return { harness, el, ask };
    }

    it('asks first, and sends nothing when the answer is no', async () => {
      const { harness, el } = await open();
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
      expect(button(el, 2, 'password')!.textContent!.trim()).toBe('إعادة تعيين كلمة المرور');
      button(el, 2, 'password')!.click();
      await harness.fixture.whenStable();
      expect(ask.mock.calls[0][0]).toContain('منى السيد');
      http.expectNone('/api/users/2/password');
      expect(panel(el)).toBeNull();
    });

    it('shows the temporary password once, until it is closed', async () => {
      const { harness, el } = await reset();
      expect(text(el, 'app-temporary-password h3')).toContain('منى السيد');
      expect(text(el, 'app-temporary-password code')).toBe('abcd-2345-efgh');

      panel(el)!.querySelector<HTMLButtonElement>('button.done')!.click();
      await harness.fixture.whenStable();
      expect(panel(el)).toBeNull();
      expect(el.textContent).not.toContain('abcd-2345-efgh');
    });

    it('drops it when another form opens or another change runs', async () => {
      const { harness, el } = await reset();
      button(el, 3, 'edit')!.click();
      await harness.fixture.whenStable();
      expect(panel(el)).toBeNull();

      button(el, 2, 'password')!.click();
      await harness.fixture.whenStable();
      http.expectOne('/api/users/2/password').flush({ password: 'wxyz-6789-stuv' });
      await harness.fixture.whenStable();
      expect(el.querySelector('form.edit')).toBeNull();
      expect(text(el, 'app-temporary-password code')).toBe('wxyz-6789-stuv');

      button(el, 3, 'active')!.click();
      await harness.fixture.whenStable();
      expect(panel(el)).toBeNull();
      http.expectOne('/api/users/3/active').flush(staff[2]);
      http.expectOne('/api/users').flush(staff);
    });

    it('says why the server refused', async () => {
      const { harness, el } = await open();
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      button(el, 2, 'password')!.click();
      await harness.fixture.whenStable();
      http
        .expectOne('/api/users/2/password')
        .flush({ errors: { id: ['not_master'] } }, { status: 409, statusText: 'Conflict' });
      await harness.fixture.whenStable();
      expect(text(el, '[role=alert]')).toContain('للمدير الماستر فقط');
      expect(panel(el)).toBeNull();
      expect(button(el, 2, 'password')!.disabled).toBe(false);
    });
  });

  const managers: StaffUser[] = [
    ...staff,
    {
      id: 4,
      fullName: 'هالة فؤاد',
      email: null,
      phone: '01000000004',
      role: 'Manager',
      isActive: true,
      permissions: permissionList.map((p) => p.key),
      level: 'master',
    },
    {
      id: 5,
      fullName: 'عمر نبيل',
      email: null,
      phone: '01000000005',
      role: 'Manager',
      isActive: true,
      permissions: permissionList.map((p) => p.key),
      level: 'manager',
    },
    {
      id: 6,
      fullName: 'نادر سمير',
      email: null,
      phone: '01000000006',
      role: 'Employee',
      isActive: true,
      permissions: ['payments', 'finance_reports'],
      titleId: 7,
      titleName: 'محاسب',
    },
  ];
  const accountant: StaffTitle = {
    id: 7,
    name: 'محاسب',
    permissions: ['payments', 'finance_reports'],
    members: 1,
  };

  it('names each level, and the owner makes and unmakes master managers', async () => {
    const { harness, el } = await open('owner', managers, [accountant]);
    expect(cells(el, 4)[2]).toBe('مدير ماستر');
    expect(cells(el, 5)[2]).toBe('مدير');
    expect(cells(el, 6)[2]).toBe('محاسب صلاحيتان');
    expect(button(el, 4, 'master')!.textContent!.trim()).toBe('إلغاء الماستر');
    expect(button(el, 5, 'master')!.textContent!.trim()).toBe('اجعله مديرًا ماستر');
    expect(button(el, 2, 'master')).toBeNull();

    button(el, 5, 'master')!.click();
    const put = http.expectOne('/api/users/5/master');
    expect([put.request.method, put.request.body]).toEqual(['PUT', { master: true }]);
    put.flush({ ...managers[4], level: 'master' });
    http.expectOne('/api/users').flush(managers);
    await harness.fixture.whenStable();
    expect(text(el, '[role=status]')).toBe('أصبح عمر نبيل مديرًا ماستر.');
  });

  it('lets a master manager run managers and employees, but not the owner or masters', async () => {
    const { el } = await open('master', managers);
    expect(row(el, 1).querySelector('button')).toBeNull();
    expect(row(el, 4).querySelector('button')).toBeNull();
    expect(button(el, 5, 'role')!.textContent!.trim()).toBe('اجعله موظفًا');
    expect(button(el, 5, 'master')).toBeNull();
    expect(button(el, 2, 'role')!.textContent!.trim()).toBe('اجعله مديرًا');
    const roles = Array.from(el.querySelectorAll<HTMLOptionElement>('#staff-role option'));
    expect(roles.map((o) => o.value)).toEqual(['Employee', 'Manager']);
  });

  it('lets an ordinary manager change employees only', async () => {
    const { el } = await open('manager', managers);
    for (const id of [1, 4, 5]) {
      expect(row(el, id).querySelector('button')).toBeNull();
    }
    expect(button(el, 2, 'edit')).not.toBeNull();
    expect(button(el, 2, 'permissions')).not.toBeNull();
    // Making a manager is for master managers.
    expect(button(el, 2, 'role')).toBeNull();
    const roles = Array.from(el.querySelectorAll<HTMLOptionElement>('#staff-role option'));
    expect(roles.map((o) => o.value)).toEqual(['Employee']);
  });

  it('adds an employee with a job title', async () => {
    const { harness, el } = await open('manager', staff, [accountant]);
    type(el.querySelector<HTMLInputElement>('#staff-name')!, 'نادر سمير');
    type(el.querySelector<HTMLInputElement>('#staff-phone')!, '01000000006');
    choose(el.querySelector<HTMLSelectElement>('#staff-job')!, 'محاسب');
    type(el.querySelector<HTMLInputElement>('#staff-password')!, 'Temp-pass-1');
    el.querySelector<HTMLButtonElement>(
      'section[aria-labelledby=add-title] button[type=submit]',
    )!.click();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/users');
    expect(post.request.body).toEqual({
      fullName: 'نادر سمير',
      email: null,
      phone: '01000000006',
      role: 'Employee',
      password: 'Temp-pass-1',
      titleId: 7,
    });
    post.flush(managers[5]);
    http.expectOne('/api/users').flush(managers);
    http.expectOne('/api/staff-titles').flush([{ ...accountant, members: 2 }]);
    await harness.fixture.whenStable();
    expect(text(el, 'tr[data-title="7"] td:nth-child(3)')).toBe('2');
  });

  it('gives an employee a job title, or permissions of their own', async () => {
    const { harness, el } = await open('owner', managers, [accountant]);
    const boxes = () =>
      Array.from(el.querySelectorAll<HTMLInputElement>('form.permissions input:checked')).map(
        (i) => i.dataset['permission'],
      );

    button(el, 2, 'permissions')!.click();
    await harness.fixture.whenStable();
    const select = el.querySelector<HTMLSelectElement>('#grant-title')!;
    expect(select.value).toBe('');
    choose(select, 'محاسب');
    await harness.fixture.whenStable();
    expect(boxes()).toEqual(['payments', 'finance_reports']);
    expect(el.querySelector<HTMLFieldSetElement>('form.permissions fieldset')!.disabled).toBe(true);
    el.querySelector<HTMLFormElement>('form.permissions')!.dispatchEvent(new Event('submit'));
    const put = http.expectOne('/api/users/2/title');
    expect([put.request.method, put.request.body]).toEqual(['PUT', { titleId: 7 }]);
    put.flush({ ...staff[1], titleId: 7, titleName: 'محاسب' });
    http.expectOne('/api/users').flush(managers);
    http.expectOne('/api/staff-titles').flush([{ ...accountant, members: 2 }]);
    await harness.fixture.whenStable();
    expect(text(el, '[role=status]')).toBe('تم حفظ وظيفة منى السيد.');

    // A titled employee opens on their title; their own permissions leave it.
    button(el, 6, 'permissions')!.click();
    await harness.fixture.whenStable();
    expect(el.querySelector<HTMLSelectElement>('#grant-title')!.value).toBe('7');
    choose(el.querySelector<HTMLSelectElement>('#grant-title')!, 'صلاحيات خاصة');
    await harness.fixture.whenStable();
    el.querySelector<HTMLInputElement>('form.permissions input[data-permission="exams"]')!.click();
    await harness.fixture.whenStable();
    el.querySelector<HTMLFormElement>('form.permissions')!.dispatchEvent(new Event('submit'));
    const own = http.expectOne('/api/users/6/permissions');
    expect(own.request.body).toEqual({ permissions: ['payments', 'exams', 'finance_reports'] });
    own.flush({ ...managers[5], titleId: null, titleName: null });
    http.expectOne('/api/users').flush(managers);
    http.expectOne('/api/staff-titles').flush([accountant]);
    await harness.fixture.whenStable();
  });

  it('adds, edits and deletes job titles', async () => {
    const { harness, el } = await open('manager', managers, [accountant]);
    const save = () =>
      el.querySelector<HTMLFormElement>('form.title')!.dispatchEvent(new Event('submit'));
    expect(text(el, 'tr[data-title="7"] td:nth-child(2)')).toBe('صلاحيتان');

    save();
    await harness.fixture.whenStable();
    http.expectNone('/api/staff-titles');
    expect(text(el, '#title-name + app-field-errors')).toBe('هذا الحقل مطلوب.');

    type(el.querySelector<HTMLInputElement>('#title-name')!, ' استقبال ');
    el.querySelector<HTMLInputElement>('form.title input[data-permission="attendance"]')!.click();
    el.querySelector<HTMLInputElement>('form.title input[data-permission="payments"]')!.click();
    await harness.fixture.whenStable();
    save();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/staff-titles');
    expect(post.request.body).toEqual({ name: 'استقبال', permissions: ['payments', 'attendance'] });
    post.flush({ errors: { name: ['duplicate'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    expect(text(el, '#title-name + app-field-errors')).toBe('هذه القيمة مستخدمة بالفعل.');

    save();
    http
      .expectOne((r) => r.method === 'POST' && r.url === '/api/staff-titles')
      .flush({ id: 8, name: 'استقبال', permissions: ['payments', 'attendance'], members: 0 });
    http.expectOne('/api/staff-titles').flush([accountant]);
    http.expectOne('/api/users').flush(managers);
    await harness.fixture.whenStable();
    expect(text(el, 'section.titles [role=status]')).toBe('تمت إضافة وظيفة استقبال.');
    expect(el.querySelector<HTMLInputElement>('#title-name')!.value).toBe('');

    // Editing starts from the title's own name and permissions.
    el.querySelector<HTMLButtonElement>('tr[data-title="7"] button.edit')!.click();
    await harness.fixture.whenStable();
    expect(el.querySelector<HTMLInputElement>('#title-name')!.value).toBe('محاسب');
    el.querySelector<HTMLInputElement>('form.title input[data-permission="expenses"]')!.click();
    await harness.fixture.whenStable();
    save();
    const put = http.expectOne('/api/staff-titles/7');
    expect([put.request.method, put.request.body]).toEqual([
      'PUT',
      { name: 'محاسب', permissions: ['payments', 'expenses', 'finance_reports'] },
    ]);
    put.flush({ ...accountant, permissions: put.request.body.permissions });
    http.expectOne('/api/staff-titles').flush([accountant]);
    http.expectOne('/api/users').flush(managers);
    await harness.fixture.whenStable();

    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    el.querySelector<HTMLButtonElement>('tr[data-title="7"] button.danger')!.click();
    await harness.fixture.whenStable();
    expect(ask.mock.calls[0][0]).toContain('يحتفظ بصلاحياته');
    http
      .expectOne((r) => r.method === 'DELETE' && r.url === '/api/staff-titles/7')
      .flush(accountant);
    http.expectOne('/api/staff-titles').flush([]);
    http.expectOne('/api/users').flush(managers);
    await harness.fixture.whenStable();
    expect(el.querySelector('table.staff-titles')).toBeNull();
    expect(text(el, 'section.titles [role=status]')).toBe('تم حذف وظيفة محاسب.');
  });
});

describe('staff audit entries', () => {
  const entry = (action: string, details: object): AuditItem => ({
    id: 1,
    createdAtUtc: '2026-12-13T10:00:00Z',
    actorName: 'Test Manager',
    byPlatform: false,
    action,
    entityType: 'user',
    entityRef: '2',
    details: JSON.stringify(details),
  });

  it('describes changes to staff accounts', () => {
    expect(auditActionName('settings.staff_added')).toBe('إضافة حساب');
    expect(
      describeAudit(entry('settings.staff_added', { fullName: 'منى', role: 'Employee' })),
    ).toBe('منى، موظف');
    expect(
      describeAudit(
        entry('settings.staff_role_set', { fullName: 'منى', from: 'Employee', to: 'Manager' }),
      ),
    ).toBe('منى: من موظف إلى مدير');
    expect(auditActionName('settings.staff_deactivated')).toBe('إيقاف حساب');
    expect(auditActionName('settings.staff_reactivated')).toBe('تفعيل حساب');
    expect(auditActionName('settings.staff_password_set')).toBe('إعادة تعيين كلمة مرور حساب');
    expect(auditActionName('settings.staff_updated')).toBe('تعديل بيانات حساب');
    expect(
      describeAudit(
        entry('settings.staff_updated', { fullName: 'منى', changed: ['email', 'phone'] }),
      ),
    ).toBe('منى: تعديل البريد الإلكتروني، الموبايل');
    expect(auditActionName('settings.staff_removed')).toBe('حذف حساب');
    expect(auditActionName('settings.staff_permissions_set')).toBe('تغيير صلاحيات موظف');
    expect(
      describeAudit(
        entry('settings.staff_permissions_set', {
          fullName: 'منى',
          added: ['void_receipts', 'audit_log'],
          removed: ['exams'],
        }),
      ),
    ).toBe('منى: أضيف إلغاء إيصال، سجل العمليات · سُحب الامتحانات والدرجات');
    expect(
      describeAudit(
        entry('settings.staff_permissions_set', {
          fullName: 'منى',
          added: [],
          removed: ['groups'],
        }),
      ),
    ).toBe('منى: سُحب المجموعات');
    for (const action of [
      'settings.staff_removed',
      'settings.staff_deactivated',
      'settings.staff_reactivated',
      'settings.staff_password_set',
    ]) {
      expect(describeAudit(entry(action, { fullName: 'منى' }))).toBe('منى');
    }
  });
});

describe('staff route', () => {
  async function allowed(): Promise<boolean> {
    const shell = routes.find((r) => r.children?.some((c) => c.path === 'staff'))!;
    const route = shell.children!.find((c) => c.path === 'staff')!;
    for (const guard of route.canActivate as CanActivateFn[]) {
      const value = TestBed.runInInjectionContext(() =>
        guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
      );
      const result = isObservable(value)
        ? await firstValueFrom(value as Observable<boolean | UrlTree>)
        : await value;
      if (result !== true) {
        return false;
      }
    }
    return true;
  }

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    useCentre();
  });

  it('opens for managers', async () => {
    await signInAs('Manager');
    expect(await allowed()).toBe(true);
  });

  it('stays closed to employees', async () => {
    await signInAs('Employee');
    expect(await allowed()).toBe(false);
  });
});
