import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../../app.routes';
import { SharedReport } from '../../core/api/models';
import { useCentre } from '../../testing/centre';

const token = 'Abc_123-xyz';

const report: SharedReport = {
  fullName: 'سارة محمود',
  gradeName: 'الصف الأول الثانوي',
  guardianName: 'محمود حسن',
  month: '2026-11-01',
  attendance: [{ groupName: 'رياضيات أولى', present: 6, absent: 1, excused: 1 }],
  exams: [
    {
      groupName: 'رياضيات أولى',
      title: 'الباب الأول',
      heldOn: '2026-11-07',
      maxScore: 20,
      score: 18.5,
      isAbsent: false,
      average: 15.25,
    },
  ],
  money: {
    lines: [
      {
        groupName: 'رياضيات أولى',
        netPiasters: 20000,
        paidPiasters: 5000,
        remainingPiasters: 15000,
      },
    ],
    duePiasters: 20000,
    paidPiasters: 5000,
    remainingPiasters: 15000,
    arrearsPiasters: 0,
  },
};

describe('report opened from a link', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
    useCentre(undefined, { receiptFooter: 'شكرًا لثقتكم' });
    http = TestBed.inject(HttpTestingController);
  });

  // Nothing else is asked for: not the session, so no sign-in either.
  afterEach(() => http.verify());

  async function open() {
    const harness = await RouterTestingHarness.create(`/r/${token}`);
    const el = harness.fixture.nativeElement as HTMLElement;
    return {
      el,
      request: http.expectOne(`/api/shared-reports/${token}`),
      settle: () => harness.fixture.whenStable(),
    };
  }

  const text = (el: Element | null) => el!.textContent!.replace(/[^\S\u00a0]+/g, ' ').trim();

  it('shows the report under the centre’s name, with no way into the site', async () => {
    const { el, request, settle } = await open();
    expect(text(el.querySelector('[role=status]'))).toBe('جاري التحميل…');
    request.flush(report);
    await settle();
    expect(text(el.querySelector('.centre-name'))).toBe('سنتر النور');
    expect(text(el.querySelector('h1'))).toBe('تقرير شهر نوفمبر 2026');
    expect(text(el.querySelector('.student-name'))).toBe('سارة محمود');
    expect(text(el.querySelector('.report-attendance tbody'))).toContain('رياضيات أولى');
    expect(text(el.querySelector('.report-exams .score'))).toBe('18.5 من 20');
    expect(text(el.querySelector('.owed'))).toBe('150\u00a0ج.م');
    expect(text(el.querySelector('.footer'))).toBe('شكرًا لثقتكم');
    expect(el.querySelectorAll('a, button, nav, textarea')).toHaveLength(0);
  });

  it('says plainly that a link no longer opens', async () => {
    const { el, request, settle } = await open();
    request.flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(text(el.querySelector('h1'))).toBe('الرابط غير متاح');
    expect(text(el)).toContain('اطلب من السنتر رابطًا جديدًا');
    expect(el.querySelector('.guardian-report')).toBeNull();
    expect(el.querySelectorAll('a')).toHaveLength(0);
  });

  it('lets the guardian try again when the report could not be loaded', async () => {
    const { el, request, settle } = await open();
    request.flush(null, { status: 429, statusText: 'Too Many Requests' });
    await settle();
    expect(text(el.querySelector('[role=alert]'))).toContain('حاول مرة أخرى');
    el.querySelector<HTMLButtonElement>('button')!.click();
    http.expectOne(`/api/shared-reports/${token}`).flush(report);
    await settle();
    expect(text(el.querySelector('.student-name'))).toBe('سارة محمود');
  });
});
