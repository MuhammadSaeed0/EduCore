import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { vi } from 'vitest';
import { StudentMonthlyReport } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { useCentre } from '../../testing/centre';
import { signInAs } from '../../testing/test-helpers';
import { StudentReportPage } from './student-report.page';

const report: StudentMonthlyReport = {
  studentId: 7,
  fullName: 'سارة محمود',
  gradeName: 'الصف الأول الثانوي',
  guardianName: 'محمود حسن',
  month: '2026-11-01',
  attendance: [
    { groupId: 1, groupName: 'رياضيات أولى', present: 6, absent: 1, excused: 1 },
    { groupId: 2, groupName: 'فيزياء أولى', present: 0, absent: 0, excused: 0 },
  ],
  exams: [
    {
      examId: 4,
      groupName: 'رياضيات أولى',
      title: 'الباب الأول',
      heldOn: '2026-11-07',
      maxScore: 20,
      score: 18.5,
      isAbsent: false,
      average: 15.25,
    },
    {
      examId: 5,
      groupName: 'رياضيات أولى',
      title: 'الباب الثاني',
      heldOn: '2026-11-21',
      maxScore: 20,
      score: null,
      isAbsent: true,
      average: null,
    },
  ],
  money: {
    lines: [
      {
        chargeId: 9,
        groupName: 'رياضيات أولى',
        netPiasters: 20000,
        paidPiasters: 5000,
        remainingPiasters: 15000,
      },
      {
        chargeId: 10,
        groupName: 'فيزياء أولى',
        netPiasters: 15000,
        paidPiasters: 15000,
        remainingPiasters: 0,
      },
    ],
    duePiasters: 35000,
    paidPiasters: 20000,
    remainingPiasters: 15000,
    arrearsPiasters: 10000,
  },
};

describe('guardian monthly report', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'students/:id/report', component: StudentReportPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-14' } },
      ],
    });
    useCentre(undefined, { receiptFooter: 'شكرًا لثقتكم' });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(url = '/students/7/report?month=2026-11', value = report, month = '2026-11') {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create(url);
    http
      .expectOne(
        (r) => r.url === '/api/students/7/monthly-report' && r.params.get('month') === month,
      )
      .flush(value);
    await harness.fixture.whenStable();
    return { el: harness.routeNativeElement!, harness };
  }

  const text = (el: Element | null) => el!.textContent!.replace(/[^\S ]+/g, ' ').trim();
  const rows = (el: Element) =>
    Array.from(el.querySelectorAll('tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td')).map((c) => text(c)),
    );
  const details = (el: Element) =>
    Array.from(el.querySelectorAll(':scope > dt')).map((dt) => [
      text(dt),
      text(dt.nextElementSibling),
    ]);

  it('shows the month’s attendance, exams and money under the centre’s name', async () => {
    const { el } = await open();
    expect(text(el.querySelector('.centre-name'))).toBe('سنتر النور');
    expect(text(el.querySelector('h1'))).toBe('تقرير شهر نوفمبر 2026');
    expect(details(el.querySelector('.guardian-report > .details')!)).toEqual([
      ['الطالب', 'سارة محمود'],
      ['الصف', 'الصف الأول الثانوي'],
      ['ولي الأمر', 'محمود حسن'],
    ]);
    expect(rows(el.querySelector('.report-attendance')!)).toEqual([
      ['رياضيات أولى', '6', '1', '1'],
      ['فيزياء أولى', '0', '0', '0'],
    ]);
    expect(rows(el.querySelector('.report-exams')!)).toEqual([
      ['07/11/2026', 'الباب الأول', 'رياضيات أولى', '18.5 من 20', '15.25 من 20'],
      ['21/11/2026', 'الباب الثاني', 'رياضيات أولى', 'غائب', '—'],
    ]);
    const money = el.querySelector('.report-money')!;
    expect(rows(money)).toEqual([
      ['رياضيات أولى', '200 ج.م', '50 ج.م', '150 ج.م'],
      ['فيزياء أولى', '150 ج.م', '150 ج.م', '0 ج.م'],
    ]);
    expect(Array.from(money.querySelectorAll('tfoot th, tfoot td')).map((c) => text(c))).toEqual([
      'الإجمالي',
      '350 ج.م',
      '200 ج.م',
      '150 ج.م',
    ]);
    expect(details(money.querySelector('.money-totals')!)).toEqual([
      ['متأخرات من شهور سابقة', '100 ج.م'],
      ['المطلوب الآن', '250 ج.م'],
    ]);
    expect(text(el.querySelector('.footer'))).toBe('شكرًا لثقتكم');
    expect(el.querySelector('.page-header a')!.getAttribute('href')).toBe('/students/7');
  });

  it('leaves out the sections whose feature is off', async () => {
    const { el } = await open(undefined, { ...report, attendance: null, money: null });
    expect(el.querySelector('.report-attendance')).toBeNull();
    expect(el.querySelector('.report-money')).toBeNull();
    expect(el.querySelector('.report-exams')).not.toBeNull();
  });

  it('says when a section has nothing this month, and skips arrears of zero', async () => {
    const { el } = await open(undefined, {
      ...report,
      guardianName: null,
      attendance: [],
      exams: [],
      money: {
        lines: [],
        duePiasters: 0,
        paidPiasters: 0,
        remainingPiasters: 0,
        arrearsPiasters: 0,
      },
    });
    expect(text(el.querySelector('.report-attendance p'))).toBe('لا توجد حصص في هذا الشهر.');
    expect(text(el.querySelector('.report-exams p'))).toBe('لا توجد امتحانات في هذا الشهر.');
    expect(text(el.querySelector('.report-money p'))).toBe('لا يوجد اشتراك لهذا الشهر.');
    expect(details(el.querySelector('.money-totals')!)).toEqual([['المطلوب الآن', '0 ج.م']]);
    expect(text(el.querySelector('.guardian-report > .details'))).not.toContain('ولي الأمر');
  });

  it('opens on this month without one in the address and loads the month picked', async () => {
    const { el, harness } = await open('/students/7/report', report, '2026-12');
    const router = TestBed.inject(Router);
    const month = el.querySelector<HTMLSelectElement>(
      'app-month-picker select[aria-label="الشهر"]',
    )!;
    month.value = '10';
    month.dispatchEvent(new Event('change'));
    http
      .expectOne(
        (r) => r.url === '/api/students/7/monthly-report' && r.params.get('month') === '2026-10',
      )
      .flush({ ...report, month: '2026-10-01' });
    await harness.fixture.whenStable();
    expect(text(el.querySelector('h1'))).toBe('تقرير شهر أكتوبر 2026');
    expect(router.url).toBe('/students/7/report?month=2026-10');
  });

  it('opens WhatsApp with a link to the month shown, and says how long it opens', async () => {
    const tab = { opener: {} as unknown, location: { href: '' }, close: vi.fn() };
    const opened = vi.spyOn(window, 'open').mockReturnValue(tab as unknown as Window);
    const { el, harness } = await open();
    const button = el.querySelector<HTMLButtonElement>('.send-link')!;
    expect(text(button)).toBe('إرسال لولي الأمر');
    button.click();
    const request = http.expectOne('/api/students/7/report-links?month=2026-11');
    expect(request.request.method).toBe('POST');
    await harness.fixture.whenStable();
    expect(button.disabled).toBe(true);
    request.flush({
      phone: '201012345678',
      text: 'التقرير https://alnoor.test/r/abc',
      url: 'https://alnoor.test/r/abc',
      expiresAtUtc: '2027-01-13T09:00:00Z',
    });
    await harness.fixture.whenStable();
    expect(tab.location.href).toBe(
      'https://wa.me/201012345678?text=' + encodeURIComponent('التقرير https://alnoor.test/r/abc'),
    );
    expect(text(el.querySelector('.link-sent'))).toContain('13/01/2027');
    expect(button.disabled).toBe(false);

    button.click();
    http
      .expectOne('/api/students/7/report-links?month=2026-11')
      .flush({ errors: { phone: ['no_mobile'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();
    expect(tab.close).toHaveBeenCalled();
    expect(text(el.querySelector('[role=alert]'))).toContain('لا يوجد رقم موبايل');
    expect(el.querySelector('.link-sent')).toBeNull();
    opened.mockRestore();
  });

  it('ignores a month in the future and prints the typed note on A4 without saving it', async () => {
    const { el, harness } = await open('/students/7/report?month=2027-01', report, '2026-12');
    expect(el.querySelector('.report-note')).toBeNull();
    const note = el.querySelector<HTMLTextAreaElement>('#report-note')!;
    note.value = '  سارة محتاجة تراجع الباب الثاني  ';
    note.dispatchEvent(new Event('input'));
    await harness.fixture.whenStable();
    expect(text(el.querySelector('.report-note p'))).toBe('سارة محتاجة تراجع الباب الثاني');

    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    el.querySelector<HTMLButtonElement>('.page-header button:not(.send-link)')!.click();
    expect(print).toHaveBeenCalled();
    expect(Array.from(document.head.querySelectorAll('style')).map((s) => s.textContent)).toContain(
      '@page { size: A4 portrait; margin: 12mm; }',
    );
    // Laid out as printed while printing, back to the screen layout afterwards.
    const sheet = el.querySelector('.guardian-report')!;
    expect(sheet.classList).toContain('print-fit');
    window.dispatchEvent(new Event('afterprint'));
    expect(sheet.classList).not.toContain('print-fit');
    window.dispatchEvent(new Event('beforeprint'));
    expect(sheet.classList).toContain('print-fit');
    print.mockRestore();
    harness.fixture.destroy();
  });

  it('only prints when the plan has no report link', async () => {
    useCentre(['attendance', 'exams', 'billing']);
    const { el } = await open();
    expect(el.querySelector('.send-link')).toBeNull();
    expect(text(el.querySelector('.report-note-field'))).not.toContain('الرابط');
    expect(text(el.querySelector('.page-header'))).toContain('طباعة');
  });
});
