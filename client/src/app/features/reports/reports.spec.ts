import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { MonthlyReport } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { signInAs } from '../../testing/test-helpers';
import { MonthlyReportPage } from './monthly-report.page';
import { OverduePage } from './overdue.page';
import { useCentre } from '../../testing/centre';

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

describe('report pages', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'reports/overdue', component: OverduePage },
          { path: 'reports/monthly', component: MonthlyReportPage },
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

  it('lists overdue students with how long and how much, and a link to collect', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/reports/overdue');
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
    expect(rows(el)[0].slice(1, 7)).toEqual([
      'الصف الأول الثانوي',
      '01011111111',
      '01022222222',
      '2',
      'نوفمبر 2026',
      '450 ج.م',
    ]);
    expect(el.querySelector('td.row-actions a')!.getAttribute('href')).toBe(
      '/payments/new?studentId=7',
    );
    // Employees do not see the monthly report.
    expect(el.querySelector('.tabs')!.textContent).not.toContain('التقرير الشهري');

    Array.from(el.querySelectorAll('button'))
      .find((b) => b.textContent!.trim() === 'التالي')!
      .click();
    http
      .expectOne('/api/reports/overdue?page=2')
      .flush({ items: [], total: 51, page: 2, pageSize: 50 });
  });

  it('hides the monthly tab from managers when the monthly report is off', async () => {
    useCentre(['attendance', 'billing']);
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/reports/overdue');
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
    expect(pairs).toContain('المحصل من اشتراكات الشهر=500 ج.م');
    expect(pairs).toContain('النقدية المستلمة في الشهر=650 ج.م');
    expect(pairs).toContain('عدد الإيصالات=4 · الملغاة 1');
    expect(rows(el.querySelector('table.groups')!)).toEqual([
      ['رياضيات أولى', 'أحمد علي', '3', '800 ج.م', '500 ج.م', '300 ج.م'],
    ]);
    expect(rows(el.querySelector('table.teachers')!)).toEqual([
      ['أحمد علي', '1', '800 ج.م', '500 ج.م', '300 ج.م'],
    ]);
    expect(el.querySelector('.tabs')!.textContent).toContain('التقرير الشهري');

    const input = el.querySelector<HTMLInputElement>('input[type=month]')!;
    expect(input.max).toBe('2027-01');
    input.value = '2026-11';
    input.dispatchEvent(new Event('change'));
    http.expectOne('/api/reports/monthly?month=2026-11').flush({ ...report, month: '2026-11-01' });
  });
});
