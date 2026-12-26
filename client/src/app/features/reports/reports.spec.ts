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
import { AgingSummary, DailyCashReport, MonthlyReport, OverdueItem } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import {
  choose,
  pickMonth,
  shownMonth,
  signInAs,
  exportButton,
  exportList,
} from '../../testing/test-helpers';
import { DailyCashPage } from './daily-cash.page';
import { MonthlyReportPage } from './monthly-report.page';
import { OverduePage } from './overdue.page';
import { ProfitReportPage } from './profit-report.page';
import { useCentre } from '../../testing/centre';

const aging: AgingSummary = {
  month: '2026-12-01',
  students: 5,
  remainingPiasters: 140000,
  buckets: [
    { age: 0, students: 4, amountPiasters: 80000 },
    { age: 1, students: 2, amountPiasters: 45000 },
    { age: 2, students: 0, amountPiasters: 0 },
    { age: 3, students: 1, amountPiasters: 15000 },
  ],
};

const overdueRow: OverdueItem = {
  studentId: 7,
  studentName: 'سارة محمود',
  phone: null,
  guardianPhone: null,
  gradeName: 'الصف الأول الثانوي',
  isActive: true,
  months: 3,
  oldestMonth: '2026-08-01',
  remainingPiasters: 15000,
  thisMonthPiasters: 0,
  oneMonthLatePiasters: 0,
  twoMonthsLatePiasters: 0,
  olderPiasters: 15000,
};

const report: MonthlyReport = {
  month: '2026-12-01',
  charges: 3,
  amountPiasters: 90000,
  discountPiasters: 10000,
  netPiasters: 80000,
  collectedPiasters: 50000,
  remainingPiasters: 30000,
  cashReceivedPiasters: 65000,
  payments: 4,
  voidedPayments: 1,
  refundedPiasters: 0,
  methods: [
    { method: 1, payments: 3, amountPiasters: 40000, refundedPiasters: 0 },
    { method: 2, payments: 1, amountPiasters: 25000, refundedPiasters: 0 },
    { method: 3, payments: 0, amountPiasters: 0, refundedPiasters: 0 },
    { method: 4, payments: 0, amountPiasters: 0, refundedPiasters: 0 },
    { method: 5, payments: 0, amountPiasters: 0, refundedPiasters: 0 },
  ],
  groups: [
    {
      groupId: 5,
      groupName: 'رياضيات أولى',
      teacherId: 20,
      teacherName: 'أحمد علي',
      charges: 3,
      amountPiasters: 90000,
      discountPiasters: 10000,
      netPiasters: 80000,
      collectedPiasters: 50000,
      remainingPiasters: 30000,
    },
  ],
  teachers: [
    {
      teacherId: 20,
      teacherName: 'أحمد علي',
      groups: 1,
      netPiasters: 80000,
      collectedPiasters: 50000,
      remainingPiasters: 30000,
    },
  ],
};

const daily: DailyCashReport = {
  date: '2026-12-13',
  receivedPiasters: 55000,
  payments: 2,
  voidedPayments: 1,
  refundedPiasters: 0,
  expensesPiasters: null,
  payoutsPiasters: null,
  netPiasters: 55000,
  methods: [
    { method: 1, payments: 1, amountPiasters: 30000, refundedPiasters: 0 },
    { method: 2, payments: 0, amountPiasters: 0, refundedPiasters: 0 },
    { method: 3, payments: 1, amountPiasters: 25000, refundedPiasters: 0 },
    { method: 4, payments: 0, amountPiasters: 0, refundedPiasters: 0 },
    { method: 5, payments: 0, amountPiasters: 0, refundedPiasters: 0 },
  ],
  recorders: [
    { userId: 2, name: 'منى السيد', payments: 1, amountPiasters: 30000 },
    { userId: 1, name: 'أحمد المدير', payments: 1, amountPiasters: 25000 },
  ],
  receipts: [
    {
      id: 40,
      receiptNumber: 101,
      studentId: 7,
      studentName: 'سارة محمود',
      amountPiasters: 30000,
      method: 1,
      recordedByName: 'منى السيد',
      createdAtUtc: '2026-12-13T08:05:00',
      isVoided: false,
    },
    {
      id: 41,
      receiptNumber: 102,
      studentId: 8,
      studentName: 'علي حسن',
      amountPiasters: 10000,
      method: 2,
      recordedByName: 'منى السيد',
      createdAtUtc: '2026-12-13T09:30:00',
      isVoided: true,
    },
    {
      id: 42,
      receiptNumber: 103,
      studentId: 9,
      studentName: 'ريم عادل',
      amountPiasters: 25000,
      method: 3,
      recordedByName: 'أحمد المدير',
      createdAtUtc: '2026-12-13T10:00:00',
      isVoided: false,
    },
  ],
  refunds: [],
};

describe('report pages', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'reports/overdue', component: OverduePage },
          { path: 'reports/monthly', component: MonthlyReportPage },
          { path: 'reports/profit', component: ProfitReportPage },
          { path: 'reports/daily', component: DailyCashPage },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const rows = (el: Element) =>
    Array.from(el.querySelectorAll('tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td')).map((td) => td.textContent!.trim()),
    );

  it('opens on the filter a link asks for (earlier months, from the home page)', async () => {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/reports/overdue?minAge=1');
    http.expectOne('/api/reports/overdue/aging').flush(aging);
    http
      .expectOne('/api/reports/overdue?minAge=1')
      .flush({ items: [], total: 0, page: 1, pageSize: 50 });
    await harness.fixture.whenStable();
    const select = harness.routeNativeElement!.querySelector<HTMLSelectElement>('#min-age')!;
    expect(select.selectedOptions[0].textContent!.trim()).toBe('المتأخر شهرًا فأكثر');
    await exportList(harness.routeNativeElement!, '/api/reports/overdue/export?minAge=1');
  });

  it('offers employees no export of the overdue list', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/reports/overdue');
    http.expectOne('/api/reports/overdue/aging').flush(aging);
    http.expectOne('/api/reports/overdue').flush({ items: [], total: 0, page: 1, pageSize: 50 });
    await harness.fixture.whenStable();
    expect(exportButton(harness.routeNativeElement!)).toBeUndefined();
  });

  it('lists overdue students with how long and how much, and a link to collect', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/reports/overdue');
    http.expectOne('/api/reports/overdue/aging').flush(aging);
    http.expectOne('/api/reports/overdue').flush({
      items: [
        {
          studentId: 7,
          studentName: 'سارة محمود',
          phone: '01011111111',
          guardianPhone: '01022222222',
          gradeName: 'الصف الأول الثانوي',
          isActive: false,
          months: 2,
          oldestMonth: '2026-11-01',
          remainingPiasters: 45000,
          thisMonthPiasters: 20000,
          oneMonthLatePiasters: 25000,
          twoMonthsLatePiasters: 0,
          olderPiasters: 0,
        },
      ],
      total: 51,
      page: 1,
      pageSize: 50,
    });
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;
    expect(el.querySelector('tbody td a')!.textContent).toBe('سارة محمود');
    expect(el.querySelector('tbody td .badge')!.textContent).toBe('مؤرشف');
    expect(rows(el.querySelector('table.overdue')!)[0].slice(1, 11)).toEqual([
      'الصف الأول الثانوي',
      '01011111111',
      '01022222222',
      '2',
      'نوفمبر 2026',
      '200\u00a0ج.م',
      '250\u00a0ج.م',
      '0\u00a0ج.م',
      '0\u00a0ج.م',
      '450\u00a0ج.م',
    ]);

    // What everyone owes, by age.
    const ages = Array.from(el.querySelectorAll('table.aging tr')).map((r) =>
      Array.from(r.querySelectorAll('th, td')).map((c) => c.textContent!.trim()),
    );
    expect(ages).toEqual([
      ['العمر', 'عدد الطلاب', 'المبلغ'],
      ['هذا الشهر', '4', '800\u00a0ج.م'],
      ['متأخر شهر', '2', '450\u00a0ج.م'],
      ['متأخر شهرين', '0', '0\u00a0ج.م'],
      ['متأخر 3 شهور فأكثر', '1', '150\u00a0ج.م'],
      ['الإجمالي', '5', '1,400\u00a0ج.م'],
    ]);
    expect(el.querySelector('#aging-title')!.textContent).toContain('ديسمبر 2026');
    expect(el.querySelector('td.row-actions a')!.getAttribute('href')).toBe(
      '/payments/new?studentId=7',
    );

    // On phones: a compact card with tappable phones; the small aging table stays a table.
    const overdue = el.querySelector('table.overdue')!;
    expect(overdue.classList).toContain('compact');
    expect(
      Array.from(overdue.querySelectorAll('a.tel')).map((a) => a.getAttribute('href')),
    ).toEqual(['tel:01011111111', 'tel:01022222222']);
    const cells = overdue.querySelectorAll('tbody tr:first-child td');
    expect(cells[0].classList).toContain('phone-head');
    expect(cells[10].classList).toContain('phone-key');
    expect(cells[10].getAttribute('data-label')).toBe('الإجمالي');
    expect(el.querySelector('table.aging')!.classList).toContain('stay-table');
    expect(el.querySelector('table.aging')!.classList).not.toContain('cards-on-phone');
    // Employees do not see the monthly report.
    expect(el.querySelector('.tabs')!.textContent).not.toContain('التقرير الشهري');
    expect(el.querySelector('.tabs')!.textContent).not.toContain('إقفال الشهور');

    Array.from(el.querySelectorAll('button'))
      .find((b) => b.textContent!.trim() === 'التالي')!
      .click();
    http
      .expectOne('/api/reports/overdue?page=2')
      .flush({ items: [], total: 51, page: 2, pageSize: 50 });
  });

  it('offers a WhatsApp reminder only to students with a mobile WhatsApp can reach', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/reports/overdue');
    http.expectOne('/api/reports/overdue/aging').flush(aging);
    http.expectOne('/api/reports/overdue').flush({
      items: [
        {
          ...overdueRow,
          studentId: 1,
          studentName: 'ولي أمر بموبايل',
          guardianPhone: '01022222222',
        },
        { ...overdueRow, studentId: 2, studentName: 'طالب بموبايل', phone: '01511111111' },
        { ...overdueRow, studentId: 3, studentName: 'تليفون أرضي', guardianPhone: '0223456789' },
      ],
      total: 3,
      page: 1,
      pageSize: 50,
    });
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;
    const offered = Array.from(el.querySelectorAll('table.overdue tbody tr')).map(
      (r) => r.querySelector('app-whatsapp-reminder button') !== null,
    );
    expect(offered).toEqual([true, true, false]);
    expect(el.querySelector('app-whatsapp-reminder button')!.getAttribute('aria-label')).toContain(
      'ولي أمر بموبايل',
    );
  });

  it('keeps only older debts when asked, and drops a late answer for another choice', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/reports/overdue');
    http.expectOne('/api/reports/overdue/aging').flush(aging);
    http.expectOne('/api/reports/overdue').flush({ items: [], total: 0, page: 1, pageSize: 50 });
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;
    const select = el.querySelector<HTMLSelectElement>('#min-age')!;
    expect(Array.from(select.options).map((o) => o.textContent!.trim())).toEqual([
      'كل المتأخرات',
      'المتأخر شهرًا فأكثر',
      'المتأخر شهرين فأكثر',
      'المتأخر 3 شهور فأكثر',
    ]);

    choose(select, 'المتأخر شهرين فأكثر');
    const two = http.expectOne('/api/reports/overdue?minAge=2');
    choose(select, 'المتأخر 3 شهور فأكثر');
    const three = http.expectOne('/api/reports/overdue?minAge=3');
    two.flush({ items: [{ ...overdueRow, studentName: 'قديم' }], total: 1, page: 1, pageSize: 50 });
    await harness.fixture.whenStable();
    expect(el.querySelector('table.overdue tbody')!.textContent).not.toContain('قديم');
    three.flush({ items: [overdueRow], total: 51, page: 1, pageSize: 50 });
    await harness.fixture.whenStable();
    expect(el.querySelector('table.overdue tbody a')!.textContent).toBe('سارة محمود');
    expect(select.value).toBe('3');

    // Paging keeps the choice.
    Array.from(el.querySelectorAll('button'))
      .find((b) => b.textContent!.trim() === 'التالي')!
      .click();
    http
      .expectOne('/api/reports/overdue?page=2&minAge=3')
      .flush({ items: [], total: 51, page: 2, pageSize: 50 });
  });

  it('hides the monthly tab from managers when the monthly report is off', async () => {
    useCentre(['attendance', 'billing']);
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/reports/overdue');
    http.expectOne('/api/reports/overdue/aging').flush(aging);
    http.expectOne('/api/reports/overdue').flush({ items: [], total: 0, page: 1, pageSize: 50 });
    await harness.fixture.whenStable();
    const tabs = harness.routeNativeElement!.querySelector('.tabs')!;
    expect(tabs.textContent).toContain('المتأخرات');
    expect(tabs.textContent).not.toContain('التقرير الشهري');
  });

  it('shows the month’s totals, per group and per teacher, and loads another month', async () => {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/reports/monthly');
    http.expectOne('/api/reports/monthly?month=2026-12').flush(report);
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;

    const summary = el.querySelector('section[aria-labelledby="summary-title"]')!;
    expect(summary.querySelector('h2')!.textContent).toBe('ديسمبر 2026');
    const pairs = Array.from(summary.querySelectorAll('dt')).map(
      (dt) => `${dt.textContent!.trim()}=${dt.nextElementSibling!.textContent!.trim()}`,
    );
    expect(pairs).toContain('المحصل من اشتراكات الشهر=500\u00a0ج.م');
    expect(pairs).toContain('المستلم في الشهر=650\u00a0ج.م');
    expect(pairs).toContain('منه نقدي=400\u00a0ج.م');
    // Only the methods used that month are listed.
    expect(rows(el.querySelector('table.methods')!)).toEqual([
      ['نقدي', '3', '400\u00a0ج.م'],
      ['فودافون كاش أو محفظة', '1', '250\u00a0ج.م'],
    ]);
    expect(pairs).toContain('عدد الإيصالات=4 · الملغاة 1');
    expect(rows(el.querySelector('table.groups')!)).toEqual([
      ['رياضيات أولى', 'أحمد علي', '3', '800\u00a0ج.م', '500\u00a0ج.م', '300\u00a0ج.م'],
    ]);
    expect(rows(el.querySelector('table.teachers')!)).toEqual([
      ['أحمد علي', '1', '800\u00a0ج.م', '500\u00a0ج.م', '300\u00a0ج.م'],
    ]);
    expect(el.querySelector('.tabs')!.textContent).toContain('التقرير الشهري');

    const picker = el.querySelector('app-month-picker')!;
    expect(shownMonth(picker)).toBe('2026-12');
    // Next month may be opened too.
    expect(picker.querySelectorAll('select')[1].options[0].value).toBe('2027');
    pickMonth(picker, '2026-11');
    http.expectOne('/api/reports/monthly?month=2026-11').flush({ ...report, month: '2026-11-01' });
  });

  it('shows the month’s cash, expenses by category and what is left', async () => {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/reports/profit');
    http.expectOne('/api/reports/profit?month=2026-12').flush({
      month: '2026-12-01',
      cashReceivedPiasters: 650000,
      refundedPiasters: 0,
      expensesPiasters: 500000,
      teacherPayoutsPiasters: 20000,
      netPiasters: 130000,
      categories: [
        { category: 1, count: 1, amountPiasters: 500000 },
        { category: 4, count: 2, amountPiasters: 20000 },
      ],
    });
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;
    expect(el.querySelector('#profit-title')!.textContent).toBe('ديسمبر 2026');
    expect(el.querySelector('dd.cash')!.textContent).toBe('6,500\u00a0ج.م');
    expect(el.querySelector('dd.spent')!.textContent).toBe('5,000\u00a0ج.م');
    expect(el.querySelector('dd.payouts')!.textContent).toBe('200\u00a0ج.م');
    expect(el.querySelector('dd.net')!.textContent).toBe('1,300\u00a0ج.م');
    expect(el.querySelector('dd.net')!.classList).not.toContain('loss');
    expect(rows(el.querySelector('table.categories')!)).toEqual([
      ['إيجار', '1', '5,000\u00a0ج.م'],
      ['أدوات ومستلزمات', '2', '200\u00a0ج.م'],
    ]);
    expect(el.querySelector('.tabs')!.textContent).toContain('صافي الربح');

    const picker = el.querySelector('app-month-picker')!;
    expect(shownMonth(picker)).toBe('2026-12');
    expect(picker.querySelectorAll('select')[1].options[0].value).toBe('2026');
    pickMonth(picker, '2026-11');
    http.expectOne('/api/reports/profit?month=2026-11').flush({
      month: '2026-11-01',
      cashReceivedPiasters: 0,
      refundedPiasters: 0,
      expensesPiasters: 30000,
      teacherPayoutsPiasters: 0,
      netPiasters: -30000,
      categories: [],
    });
    await harness.fixture.whenStable();
    expect(el.querySelector('dd.net')!.classList).toContain('loss');
    expect(el.querySelector('table.categories tbody')!.textContent).toContain(
      'لا توجد مصروفات في هذا الشهر.',
    );
  });

  it('hides the profit tab when expenses are off', async () => {
    useCentre(['attendance', 'billing', 'monthly_report']);
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/reports/overdue');
    http.expectOne('/api/reports/overdue/aging').flush(aging);
    http.expectOne('/api/reports/overdue').flush({ items: [], total: 0, page: 1, pageSize: 50 });
    await harness.fixture.whenStable();
    expect(harness.routeNativeElement!.querySelector('.tabs')!.textContent).not.toContain(
      'صافي الربح',
    );
  });

  describe('daily cash', () => {
    const text = (el: Element, selector: string) => el.querySelector(selector)?.textContent?.trim();

    it('shows the day’s cash by who took it, and every receipt', async () => {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/reports/daily');
      http.expectOne('/api/reports/daily?date=2026-12-13').flush(daily);
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      expect(text(el, '.tabs a.active')).toBe('خزنة اليوم');
      expect(text(el, 'dd.received')).toBe('550\u00a0ج.م');
      expect(text(el, 'dd.payments')).toBe('2');
      expect(text(el, 'dd.voided')).toBe('1');
      // Without expenses or payouts there is nothing to subtract.
      expect(el.querySelector('dd.spent, dd.payouts, dd.net')).toBeNull();
      expect(rows(el.querySelector('table.recorders')!)).toEqual([
        ['منى السيد', '1', '300\u00a0ج.م'],
        ['أحمد المدير', '1', '250\u00a0ج.م'],
      ]);
      const receipts = rows(el.querySelector('table.receipts')!);
      expect(receipts[0]).toEqual([
        '101',
        'سارة محمود',
        '300\u00a0ج.م',
        'نقدي',
        'منى السيد',
        '10:05',
      ]);
      expect(text(el, 'dd.cash')).toBe('300\u00a0ج.م');
      expect(rows(el.querySelector('table.methods')!)).toEqual([
        ['نقدي', '1', '300\u00a0ج.م'],
        ['إنستاباي', '1', '250\u00a0ج.م'],
      ]);
      expect(receipts[1][0]).toContain('ملغى');
      expect(el.querySelector('tr[data-payment="41"]')!.classList).toContain('voided');
      expect(el.querySelector('tr[data-payment="40"] a')!.getAttribute('href')).toBe(
        '/payments/40',
      );
    });

    it('subtracts what a manager can see going out, and loads another day', async () => {
      await signInAs('Manager');
      const harness = await RouterTestingHarness.create('/reports/daily');
      http
        .expectOne('/api/reports/daily?date=2026-12-13')
        .flush({ ...daily, expensesPiasters: 20000, payoutsPiasters: 50000, netPiasters: -15000 });
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      expect(text(el, 'dd.spent')).toBe('200\u00a0ج.م');
      expect(text(el, 'dd.payouts')).toBe('500\u00a0ج.م');
      // The minus sign keeps its place in right-to-left text.
      expect(text(el, 'dd.net')).toBe('\u200e-150\u00a0ج.م');
      expect(el.querySelector('dd.net')!.classList).toContain('loss');

      const input = el.querySelector<HTMLInputElement>('input[type=date]')!;
      expect(input.max).toBe('2026-12-13');
      input.value = '2026-12-10';
      input.dispatchEvent(new Event('change'));
      http.expectOne('/api/reports/daily?date=2026-12-10').flush({
        ...daily,
        date: '2026-12-10',
        recorders: [],
        receipts: [],
        payments: 0,
        receivedPiasters: 0,
        methods: daily.methods.map((m) => ({ ...m, payments: 0, amountPiasters: 0 })),
      });
      await harness.fixture.whenStable();
      expect(text(el, 'h2')).toBe('10/12/2026');
      expect(text(el, 'table.recorders tbody')).toBe('لم تُستلم مدفوعات في هذا اليوم.');
      expect(text(el, 'table.methods tbody')).toBe('لم تُستلم مدفوعات في هذا اليوم.');
      expect(text(el, 'dd.cash')).toBe('0\u00a0ج.م');
    });

    it('takes the day’s refunds out of the drawer and lists them, for employees as well', async () => {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/reports/daily');
      http.expectOne('/api/reports/daily?date=2026-12-13').flush({
        ...daily,
        refundedPiasters: 45000,
        netPiasters: 10000,
        // 350 of the cash went back, and 100 by a wallet nobody paid with that day.
        methods: daily.methods.map((m) => ({
          ...m,
          refundedPiasters: m.method === 1 ? 35000 : m.method === 2 ? 10000 : 0,
        })),
        refunds: [
          {
            id: 9,
            paymentId: 33,
            receiptNumber: 90,
            studentId: 7,
            studentName: 'سارة محمود',
            amountPiasters: 35000,
            method: 1,
            reason: 'لن يكمل',
            recordedByName: 'أحمد المدير',
            createdAtUtc: '2026-12-13T09:00:00',
          },
        ],
      });
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      expect(text(el, 'dd.refunded')).toBe('450\u00a0ج.م');
      expect(text(el, 'dd.net')).toBe('100\u00a0ج.م');
      expect(text(el, 'dd.cash')).toBe('\u200e-50\u00a0ج.م');
      expect(rows(el.querySelector('table.methods')!)).toEqual([
        ['نقدي', '1', '300\u00a0ج.م', '350\u00a0ج.م'],
        ['فودافون كاش أو محفظة', '0', '0\u00a0ج.م', '100\u00a0ج.م'],
        ['إنستاباي', '1', '250\u00a0ج.م', '0\u00a0ج.م'],
      ]);
      expect(rows(el.querySelector('table.refunds')!)).toEqual([
        ['90', 'سارة محمود', '350\u00a0ج.م', 'نقدي', 'لن يكمل', 'أحمد المدير', '11:00'],
      ]);
      expect(el.querySelector('table.refunds a')!.getAttribute('href')).toBe('/payments/33');
    });

    it('shows the month’s refunds in the monthly and profit reports', async () => {
      await signInAs('Manager');
      let harness = await RouterTestingHarness.create('/reports/monthly');
      http
        .expectOne('/api/reports/monthly?month=2026-12')
        .flush({ ...report, refundedPiasters: 15000 });
      await harness.fixture.whenStable();
      let el = harness.routeNativeElement!;
      expect(text(el, 'dd.refunded')).toBe('150\u00a0ج.م');
      expect(text(el, 'dd.received-net')).toBe('500\u00a0ج.م');

      await harness.navigateByUrl('/reports/profit');
      http.expectOne('/api/reports/profit?month=2026-12').flush({
        month: '2026-12-01',
        cashReceivedPiasters: 10000,
        refundedPiasters: 15000,
        expensesPiasters: 0,
        teacherPayoutsPiasters: 0,
        netPiasters: -5000,
        categories: [],
      });
      await harness.fixture.whenStable();
      el = harness.routeNativeElement!;
      expect(text(el, 'dd.refunded')).toBe('150\u00a0ج.م');
      expect(el.querySelector('dd.net')!.classList).toContain('loss');
    });

    it('shows why the server refused the day', async () => {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/reports/daily');
      http
        .expectOne('/api/reports/daily?date=2026-12-13')
        .flush({ errors: { date: ['in_future'] } }, { status: 400, statusText: 'Bad Request' });
      await harness.fixture.whenStable();
      expect(text(harness.routeNativeElement!, '[role=alert]')).toBe(
        'لا يمكن اختيار تاريخ لم يأت بعد.',
      );
    });
  });
});

describe('report routes', () => {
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

  async function allowed(path: string): Promise<boolean> {
    for (const guard of find(routes, path)!.canActivate as CanActivateFn[]) {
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

  it('opens the daily cash to employees when billing is on', async () => {
    await signInAs('Employee');
    useCentre([Feature.billing]);
    expect(await allowed('reports/daily')).toBe(true);
  });

  it('closes the daily cash when billing is off', async () => {
    await signInAs('Manager');
    useCentre([Feature.attendance]);
    expect(await allowed('reports/daily')).toBe(false);
  });
});
