import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  CanActivateFn,
  Route,
  RouterStateSnapshot,
  UrlTree,
  provideRouter,
} from '@angular/router';
import { Observable, firstValueFrom, isObservable } from 'rxjs';
import { routes } from '../../app.routes';
import { Feature } from '../../core/features';
import { RouterTestingHarness } from '@angular/router/testing';
import { GroupPayRuleItem, PayrollStatement, Payout } from '../../core/api/payroll.api';
import { describeAudit } from '../../shared/audit';
import { Clock } from '../../shared/clock';
import { useCentre } from '../../testing/centre';
import {
  choose,
  pickMonth,
  shownMonth,
  signInAs,
  type,
  exportList,
} from '../../testing/test-helpers';
import { PayrollPage } from './payroll.page';

const statement: PayrollStatement = {
  month: '2026-12-01',
  teachers: [
    {
      teacherId: 20,
      teacherName: 'أحمد علي',
      lines: [
        {
          groupId: 5,
          groupName: 'رياضيات أولى',
          rule: { kind: 1, percentBasisPoints: 7000, amountPiasters: null },
          charges: 10,
          collectedPiasters: 200000,
          sessions: 8,
          duePiasters: 140000,
        },
        {
          groupId: 6,
          groupName: 'رياضيات ثانية',
          rule: { kind: 2, percentBasisPoints: null, amountPiasters: 15000 },
          charges: 0,
          collectedPiasters: 0,
          sessions: 4,
          duePiasters: 60000,
          cancelledSessions: 2,
          makeUpSessions: 1,
        },
      ],
      duePiasters: 200000,
      paidPiasters: 50000,
      remainingPiasters: 150050,
    },
    {
      teacherId: 21,
      teacherName: 'منى حسن',
      lines: [],
      duePiasters: 0,
      paidPiasters: 1000,
      remainingPiasters: -1000,
    },
  ],
  groupsWithoutRule: [{ groupId: 7, groupName: 'فيزياء', teacherId: 21, teacherName: 'منى حسن' }],
  duePiasters: 200000,
  paidPiasters: 51000,
  remainingPiasters: 149000,
};

const payout: Payout = {
  id: 30,
  number: 4,
  teacherId: 20,
  teacherName: 'أحمد علي',
  month: '2026-12-01',
  amountPiasters: 50000,
  paidOn: '2026-12-10',
  notes: 'سلفة',
  recordedByName: 'المدير',
  createdAtUtc: '2026-12-10T08:00:00Z',
  isVoided: false,
  voidedAtUtc: null,
  voidedByName: null,
  voidReason: null,
};

const rules: GroupPayRuleItem[] = [
  {
    groupId: 5,
    groupName: 'رياضيات أولى',
    teacherId: 20,
    teacherName: 'أحمد علي',
    isActive: true,
    rule: { kind: 1, percentBasisPoints: 7000, amountPiasters: null },
    from: '2026-09-01',
    nextChange: null,
  },
  {
    groupId: 7,
    groupName: 'فيزياء',
    teacherId: 21,
    teacherName: 'منى حسن',
    isActive: true,
    rule: null,
    from: null,
    nextChange: '2027-01-01',
  },
];

const payoutsUrl = '/api/payroll/payouts?month=2026-12&pageSize=200';

describe('PayrollPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'payroll', component: PayrollPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function flushMonth(value: PayrollStatement = statement, payouts: Payout[] = [payout]): void {
    http.expectOne('/api/payroll?month=2026-12').flush(value);
    http
      .expectOne(payoutsUrl)
      .flush({ items: payouts, total: payouts.length, page: 1, pageSize: 200 });
  }

  async function open() {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/payroll');
    flushMonth();
    http.expectOne('/api/payroll/rules?month=2026-12').flush(rules);
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  const button = (el: Element, text: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text)!;
  const cells = (row: Element) =>
    Array.from(row.querySelectorAll('td, th')).map((c) =>
      c.textContent!.replace(/[^\S\u00a0]+/g, ' ').trim(),
    );

  it('exports the month’s statement to Excel', async () => {
    const { el } = await open();
    await exportList(el, '/api/payroll/export?month=2026-12');
  });

  it('shows each teacher’s due, paid and remaining, with how each group was counted', async () => {
    const { el } = await open();
    const table = el.querySelector('table.statement')!;
    expect(cells(table.querySelector('tr[data-teacher="20"]')!).slice(0, 5)).toEqual([
      'أحمد علي',
      '',
      '2,000\u00a0ج.م',
      '500\u00a0ج.م',
      '1,500.50\u00a0ج.م',
    ]);
    expect(cells(table.querySelector('tr.line[data-group="5"]')!).slice(0, 3)).toEqual([
      'رياضيات أولى',
      '70% من 2,000\u00a0ج.م',
      '1,400\u00a0ج.م',
    ]);
    expect(
      cells(table.querySelector('tr.line[data-group="6"]')!)[1].replace(/ {2,}|\n\s*/g, ' '),
    ).toBe('4 حصص × 150\u00a0ج.م منها تعويضية: 1 · ملغية: 2');
    const overpaid = table.querySelector('tr[data-teacher="21"]')!.querySelectorAll('td')[3];
    expect(overpaid.classList).toContain('loss');
    expect(cells(table.querySelector('tfoot tr')!).slice(2, 5)).toEqual([
      '2,000\u00a0ج.م',
      '510\u00a0ج.م',
      '1,490\u00a0ج.م',
    ]);
    expect(el.querySelector('.unruled')!.textContent).toContain('فيزياء (منى حسن)');
  });

  it('pays a teacher the remaining amount by default and reloads the month', async () => {
    const { harness, el } = await open();
    button(el.querySelector('tr[data-teacher="20"]')!, 'صرف').click();
    await harness.fixture.whenStable();
    expect(el.querySelector('#pay-title')!.textContent).toContain('أحمد علي');
    expect(el.querySelector('#pay-title')!.textContent).toContain('ديسمبر 2026');
    expect(el.querySelector<HTMLInputElement>('#pay-amount')!.value).toBe('1500.5');
    expect(el.querySelector<HTMLInputElement>('#pay-date')!.value).toBe('13/12/2026');

    type(el.querySelector<HTMLInputElement>('#pay-notes')!, '  باقي الشهر ');
    await harness.fixture.whenStable();
    button(el, 'تسجيل الصرف').click();
    const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/payroll/payouts');
    expect(post.request.body).toEqual({
      teacherId: 20,
      month: '2026-12-01',
      amountPiasters: 150050,
      paidOn: '2026-12-13',
      notes: 'باقي الشهر',
    });
    post.flush({ ...payout, id: 31, number: 5 }, { status: 201, statusText: 'Created' });
    flushMonth();
    await harness.fixture.whenStable();
    expect(el.querySelector('#pay-title')).toBeNull();
  });

  it('leaves the amount empty for an overpaid teacher and checks it before sending', async () => {
    const { harness, el } = await open();
    button(el.querySelector('tr[data-teacher="21"]')!, 'صرف').click();
    await harness.fixture.whenStable();
    expect(el.querySelector<HTMLInputElement>('#pay-amount')!.value).toBe('');
    button(el, 'تسجيل الصرف').click();
    await harness.fixture.whenStable();
    expect(el.querySelector('#pay-amount ~ app-field-errors')!.textContent).toContain(
      'اكتب المبلغ بالجنيه',
    );

    type(el.querySelector<HTMLInputElement>('#pay-amount')!, '10');
    await harness.fixture.whenStable();
    button(el, 'تسجيل الصرف').click();
    http
      .expectOne((r) => r.method === 'POST' && r.url === '/api/payroll/payouts')
      .flush({ errors: { paidOn: ['in_future'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    expect(
      el.querySelector('#pay-date')!.closest('.field')!.querySelector('app-field-errors')!
        .textContent,
    ).toContain('لا يمكن اختيار تاريخ لم يأت بعد.');
  });

  it('lists the month’s payouts and voids one only with a reason', async () => {
    const { harness, el } = await open();
    const row = el.querySelector('table.payouts tr[data-number="4"]')!;
    expect(cells(row).slice(0, 5)).toEqual([
      '4',
      'أحمد علي سلفة',
      '10/12/2026',
      '500\u00a0ج.م',
      'المدير',
    ]);

    button(row, 'إلغاء').click();
    await harness.fixture.whenStable();
    button(el, 'تأكيد الإلغاء').click();
    await harness.fixture.whenStable();
    expect(el.querySelector('.void-payout [role=alert]')!.textContent).toBe('اكتب سبب الإلغاء.');

    type(el.querySelector<HTMLInputElement>('#void-reason')!, 'مكرر');
    button(el, 'تأكيد الإلغاء').click();
    const request = http.expectOne('/api/payroll/payouts/30/void');
    expect(request.request.body).toEqual({ reason: 'مكرر' });
    request.flush({ ...payout, isVoided: true, voidReason: 'مكرر', voidedByName: 'المدير' });
    flushMonth(statement, [
      { ...payout, isVoided: true, voidReason: 'مكرر', voidedByName: 'المدير' },
    ]);
    await harness.fixture.whenStable();
    const voided = el.querySelector('table.payouts tr[data-number="4"]')!;
    expect(voided.textContent).toContain('ملغي');
    expect(voided.querySelector('button')).toBeNull();
  });

  it('loads another month', async () => {
    const { harness, el } = await open();
    const picker = el.querySelector('app-month-picker')!;
    expect(shownMonth(picker)).toBe('2026-12');
    expect(picker.querySelector('select')!.options[11].disabled).toBe(false);
    expect(picker.querySelectorAll('select')[1].options[0].value).toBe('2026');
    pickMonth(picker, '2026-11');
    http
      .expectOne('/api/payroll?month=2026-11')
      .flush({ ...statement, month: '2026-11-01', teachers: [], groupsWithoutRule: [] });
    http
      .expectOne('/api/payroll/payouts?month=2026-11&pageSize=200')
      .flush({ items: [], total: 0, page: 1, pageSize: 200 });
    const november = http.expectOne('/api/payroll/rules?month=2026-11');
    await harness.fixture.whenStable();
    expect(el.querySelector('table.statement')!.textContent).toContain('لا يوجد مستحقات');
    expect(el.querySelector('.unruled')).toBeNull();
    expect(el.querySelector('#rules-title')!.textContent).toContain('نوفمبر 2026');

    // October is picked before November's rules arrive: the late November answer is dropped.
    pickMonth(picker, '2026-10');
    http.expectOne('/api/payroll?month=2026-10').flush({ ...statement, month: '2026-10-01' });
    http
      .expectOne('/api/payroll/payouts?month=2026-10&pageSize=200')
      .flush({ items: [], total: 0, page: 1, pageSize: 200 });
    const october = http.expectOne('/api/payroll/rules?month=2026-10');
    november.flush([{ ...rules[0], groupName: 'قديم' }]);
    await harness.fixture.whenStable();
    expect(el.querySelector('table.rules')!.textContent).not.toContain('قديم');
    october.flush([{ ...rules[1], rule: null, nextChange: null }]);
    await harness.fixture.whenStable();
    const rows = el.querySelectorAll('table.rules tbody tr');
    expect(rows.length).toBe(1);
    expect(cells(rows[0])[2]).toBe('بدون قاعدة');
  });

  it('shows since when each rule applies and a change set ahead', async () => {
    const { el } = await open();
    const rulesTable = el.querySelector('table.rules')!;
    expect(el.querySelector('#rules-title')!.textContent).toContain('ديسمبر 2026');
    expect(cells(rulesTable.querySelector('tr[data-group="5"]')!)[2]).toBe(
      '70% من المحصل من سبتمبر 2026',
    );
    expect(cells(rulesTable.querySelector('tr[data-group="7"]')!)[2]).toBe(
      'بدون قاعدة تتغير من يناير 2027',
    );
  });

  it('sets a group’s rule, typed in percent or pounds, and removes it', async () => {
    const { harness, el } = await open();
    const rulesTable = el.querySelector('table.rules')!;

    button(rulesTable.querySelector('tr[data-group="7"]')!, 'تعديل').click();
    await harness.fixture.whenStable();
    choose(el.querySelector<HTMLSelectElement>('#rule-kind')!, 'نسبة من المحصل');
    await harness.fixture.whenStable();
    type(el.querySelector<HTMLInputElement>('#rule-value')!, '٣٣٫٣٣');
    await harness.fixture.whenStable();
    button(rulesTable, 'حفظ').click();
    const put = http.expectOne('/api/payroll/rules/7');
    expect(put.request.body).toEqual({
      kind: 1,
      percentBasisPoints: 3333,
      amountPiasters: null,
      from: '2026-12-01',
    });
    put.flush({
      ...rules[1],
      rule: { kind: 1, percentBasisPoints: 3333, amountPiasters: null },
      from: '2026-12-01',
      nextChange: null,
    });
    flushMonth();
    await harness.fixture.whenStable();
    expect(cells(rulesTable.querySelector('tr[data-group="7"]')!)[2]).toBe(
      '33.33% من المحصل من ديسمبر 2026',
    );

    button(rulesTable.querySelector('tr[data-group="5"]')!, 'تعديل').click();
    await harness.fixture.whenStable();
    expect(el.querySelector<HTMLInputElement>('#rule-value')!.value).toBe('70');
    choose(el.querySelector<HTMLSelectElement>('#rule-kind')!, 'مبلغ عن كل حصة');
    await harness.fixture.whenStable();
    type(el.querySelector<HTMLInputElement>('#rule-value')!, '150');
    await harness.fixture.whenStable();
    button(rulesTable, 'حفظ').click();
    expect(http.expectOne('/api/payroll/rules/5').request.body).toEqual({
      kind: 2,
      percentBasisPoints: null,
      amountPiasters: 15000,
      from: '2026-12-01',
    });
  });

  it('sets a change to start next month while this month keeps its rule', async () => {
    const { harness, el } = await open();
    const rulesTable = el.querySelector('table.rules')!;
    button(rulesTable.querySelector('tr[data-group="5"]')!, 'تعديل').click();
    await harness.fixture.whenStable();
    const from = el.querySelector<HTMLSelectElement>('#rule-from')!;
    expect(Array.from(from.options).map((o) => o.textContent!.trim())).toEqual([
      'ديسمبر 2026',
      'يناير 2027',
    ]);
    expect(from.value).toBe('2026-12');

    // Each edit starts from the month shown.
    choose(from, 'يناير 2027');
    button(rulesTable, 'رجوع').click();
    await harness.fixture.whenStable();
    button(rulesTable.querySelector('tr[data-group="5"]')!, 'تعديل').click();
    await harness.fixture.whenStable();
    expect(el.querySelector<HTMLSelectElement>('#rule-from')!.value).toBe('2026-12');
    expect(el.querySelector<HTMLSelectElement>('#rule-kind')!.value).toBe('1');
    button(rulesTable, 'حفظ').click();
    http
      .expectOne((r) => r.url === '/api/payroll/rules/5' && r.body.from === '2026-12-01')
      .flush({ errors: { from: ['month_closed'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    choose(el.querySelector<HTMLSelectElement>('#rule-from')!, 'يناير 2027');
    type(el.querySelector<HTMLInputElement>('#rule-value')!, '80');
    await harness.fixture.whenStable();
    button(rulesTable, 'حفظ').click();
    const put = http.expectOne('/api/payroll/rules/5');
    expect(put.request.body).toEqual({
      kind: 1,
      percentBasisPoints: 8000,
      amountPiasters: null,
      from: '2027-01-01',
    });
    put.flush({
      ...rules[0],
      rule: { kind: 1, percentBasisPoints: 8000, amountPiasters: null },
      from: '2027-01-01',
    });
    // December's list is asked again rather than showing January's rule as December's.
    http
      .expectOne('/api/payroll/rules?month=2026-12')
      .flush([{ ...rules[0], nextChange: '2027-01-01' }, rules[1]]);
    flushMonth();
    await harness.fixture.whenStable();
    expect(cells(rulesTable.querySelector('tr[data-group="5"]')!)[2]).toBe(
      '70% من المحصل من سبتمبر 2026 تتغير من يناير 2027',
    );
  });

  it('cancels a change set for a month still to come', async () => {
    const { harness, el } = await open();
    const rulesTable = el.querySelector('table.rules')!;
    // Group 5 has no change ahead; group 7 changes in January.
    expect(
      button(rulesTable.querySelector('tr[data-group="5"]')!, 'إلغاء التغيير'),
    ).toBeUndefined();
    button(rulesTable.querySelector('tr[data-group="7"]')!, 'إلغاء التغيير').click();
    http
      .expectOne((r) => r.method === 'DELETE' && r.url === '/api/payroll/rules/7/2027-01')
      .flush({ errors: { from: ['out_of_range'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    expect(el.textContent).toContain('القيمة خارج النطاق المسموح.');

    button(rulesTable.querySelector('tr[data-group="7"]')!, 'إلغاء التغيير').click();
    http.expectOne('/api/payroll/rules/7/2027-01').flush({ ...rules[1], nextChange: null });
    http
      .expectOne('/api/payroll/rules?month=2026-12')
      .flush([rules[0], { ...rules[1], nextChange: null }]);
    flushMonth();
    await harness.fixture.whenStable();
    expect(cells(rulesTable.querySelector('tr[data-group="7"]')!)[2]).toBe('بدون قاعدة');
    expect(
      button(rulesTable.querySelector('tr[data-group="7"]')!, 'إلغاء التغيير'),
    ).toBeUndefined();
  });

  it('offers no cancel for a change that is already past', async () => {
    const { harness, el } = await open();
    pickMonth(el.querySelector('app-month-picker')!, '2026-10');
    http.expectOne('/api/payroll?month=2026-10').flush({ ...statement, month: '2026-10-01' });
    http
      .expectOne('/api/payroll/payouts?month=2026-10&pageSize=200')
      .flush({ items: [], total: 0, page: 1, pageSize: 200 });
    http
      .expectOne('/api/payroll/rules?month=2026-10')
      .flush([{ ...rules[0], nextChange: '2026-12-01' }]);
    await harness.fixture.whenStable();
    const row = el.querySelector('table.rules tr[data-group="5"]')!;
    expect(cells(row)[2]).toContain('تتغير من ديسمبر 2026');
    expect(button(row, 'إلغاء التغيير')).toBeUndefined();
  });

  it('starts a change in the month shown when an earlier month is shown', async () => {
    const { harness, el } = await open();
    pickMonth(el.querySelector('app-month-picker')!, '2026-11');
    http.expectOne('/api/payroll?month=2026-11').flush({ ...statement, month: '2026-11-01' });
    http
      .expectOne('/api/payroll/payouts?month=2026-11&pageSize=200')
      .flush({ items: [], total: 0, page: 1, pageSize: 200 });
    http.expectOne('/api/payroll/rules?month=2026-11').flush(rules);
    await harness.fixture.whenStable();
    const rulesTable = el.querySelector('table.rules')!;
    button(rulesTable.querySelector('tr[data-group="5"]')!, 'تعديل').click();
    await harness.fixture.whenStable();
    expect(el.querySelector('#rule-from')).toBeNull();
    button(rulesTable, 'حفظ').click();
    expect(http.expectOne('/api/payroll/rules/5').request.body.from).toBe('2026-11-01');
  });

  it('removes a rule and shows the server’s reasons', async () => {
    const { harness, el } = await open();
    const rulesTable = el.querySelector('table.rules')!;
    button(rulesTable.querySelector('tr[data-group="5"]')!, 'تعديل').click();
    await harness.fixture.whenStable();
    type(el.querySelector<HTMLInputElement>('#rule-value')!, '200');
    await harness.fixture.whenStable();
    button(rulesTable, 'حفظ').click();
    http
      .expectOne('/api/payroll/rules/5')
      .flush(
        { errors: { percentBasisPoints: ['out_of_range'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await harness.fixture.whenStable();
    expect(rulesTable.textContent).toContain('القيمة خارج النطاق المسموح.');

    button(rulesTable, 'حفظ').click();
    http
      .expectOne('/api/payroll/rules/5')
      .flush({ errors: { from: ['month_closed'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    expect(rulesTable.textContent).toContain('هذا الشهر مقفول.');

    choose(el.querySelector<HTMLSelectElement>('#rule-kind')!, 'بدون قاعدة');
    await harness.fixture.whenStable();
    expect(el.querySelector('#rule-value')).toBeNull();
    button(rulesTable, 'حفظ').click();
    const put = http.expectOne('/api/payroll/rules/5');
    expect(put.request.body).toEqual({
      kind: null,
      percentBasisPoints: null,
      amountPiasters: null,
      from: '2026-12-01',
    });
    put.flush({ ...rules[0], rule: null, from: null });
    flushMonth();
    await harness.fixture.whenStable();
    expect(cells(rulesTable.querySelector('tr[data-group="5"]')!)[2]).toBe('بدون قاعدة');
  });
});

describe('payroll route', () => {
  function find(list: Route[], path: string): Route | undefined {
    for (const route of list) {
      if (route.path === path) {
        return route;
      }
      const child = route.children && find(route.children, path);
      if (child) {
        return child;
      }
    }
    return undefined;
  }

  async function allowed(): Promise<boolean> {
    for (const guard of find(routes, 'payroll')!.canActivate as CanActivateFn[]) {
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
  });

  it('opens for a manager when the centre has teacher payroll on', async () => {
    await signInAs('Manager');
    useCentre([Feature.teacherPayroll]);
    expect(await allowed()).toBe(true);
  });

  it('stays closed when the centre has teacher payroll off', async () => {
    await signInAs('Manager');
    useCentre([Feature.expenses]);
    expect(await allowed()).toBe(false);
  });

  it('stays closed for an employee', async () => {
    await signInAs('Employee');
    useCentre([Feature.teacherPayroll]);
    expect(await allowed()).toBe(false);
  });
});

describe('payroll audit descriptions', () => {
  const entry = (action: string, entityRef: string, details: object) => ({
    id: 1,
    createdAtUtc: '2026-12-13T10:00:00Z',
    actorName: 'المدير',
    byPlatform: false,
    action,
    entityType: 'x',
    entityRef,
    details: JSON.stringify(details),
  });

  it('describes rules and payouts', () => {
    expect(
      describeAudit(
        entry('payroll.rule_set', '5', {
          group: 'رياضيات',
          kind: 2,
          percentBasisPoints: null,
          amountPiasters: 15000,
        }),
      ),
    ).toBe('رياضيات: 150\u00a0ج.م عن كل حصة');
    expect(describeAudit(entry('payroll.rule_set', '5', { group: 'رياضيات', kind: null }))).toBe(
      'رياضيات: بدون قاعدة',
    );
    expect(
      describeAudit(
        entry('payroll.rule_set', '5', { group: 'رياضيات', kind: null, from: '2027-01' }),
      ),
    ).toBe('رياضيات: بدون قاعدة من يناير 2027');
    expect(
      describeAudit(
        entry('payroll.rule_change_cancelled', '5', { group: 'رياضيات', from: '2027-01' }),
      ),
    ).toBe('رياضيات: إلغاء التغيير المقرر من يناير 2027');
    expect(
      describeAudit(
        entry('payroll.payout_created', '4', {
          teacher: 'أحمد',
          month: '2026-12',
          amountPiasters: 50000,
        }),
      ),
    ).toBe('صرف رقم 4 لـأحمد عن ديسمبر 2026 بمبلغ 500\u00a0ج.م');
    expect(
      describeAudit(
        entry('payroll.payout_voided', '4', {
          teacher: 'أحمد',
          amountPiasters: 50000,
          reason: 'مكرر',
        }),
      ),
    ).toBe('صرف رقم 4 لـأحمد بمبلغ 500\u00a0ج.م، السبب: مكرر');
  });
});
