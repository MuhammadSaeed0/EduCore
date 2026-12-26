import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ThemeService } from '../../core/theme.service';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Group, SessionChange } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { answerSessionChanges, signInAs } from '../../testing/test-helpers';
import { HomePage } from './home.page';
import { useCentre } from '../../testing/centre';

const base: Omit<Group, 'id' | 'name' | 'schedules'> = {
  subjectId: 1,
  subjectName: 'رياضيات',
  gradeId: 10,
  gradeName: 'الصف الأول الثانوي',
  teacherId: 20,
  teacherName: 'أحمد علي',
  monthlyFeePiasters: 30000,
  isActive: true,
  activeStudents: 3,
};

describe('home page', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: '', component: HomePage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        // 2026-12-13 is a Sunday (day 0).
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  // The setup checklist and the trend ask for their own numbers; their specs cover them, so most
  // tests leave them be.
  afterEach(() => {
    answerSessionChanges();
    http.match('/api/setup');
    http.match('/api/reports/trend');
    http.verify();
  });

  it('lists the groups meeting today in time order, with a link to take attendance', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 12, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([
      {
        ...base,
        id: 1,
        name: 'مساء الأحد',
        schedules: [
          { day: 0, startTime: '18:00:00', endTime: '19:30:00' },
          { day: 3, startTime: '18:00:00', endTime: '19:30:00' },
        ],
      },
      {
        ...base,
        id: 2,
        name: 'السبت فقط',
        schedules: [{ day: 6, startTime: '10:00:00', endTime: '11:00:00' }],
      },
      {
        ...base,
        id: 3,
        name: 'صباح الأحد',
        schedules: [{ day: 0, startTime: '09:00:00', endTime: '10:30:00' }],
      },
    ]);
    await harness.fixture.whenStable();

    const section = harness.routeNativeElement!.querySelector(
      'section[aria-labelledby="today-title"]',
    )!;
    const rows = Array.from(section.querySelectorAll('tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td')).map((td) => td.textContent!.trim()),
    );
    expect(rows).toEqual([
      ['صباح الأحد', '9:00\u00a0ص - 10:30\u00a0ص', 'تسجيل الحضور'],
      ['مساء الأحد', '6:00\u00a0م - 7:30\u00a0م', 'تسجيل الحضور'],
    ]);
    expect(section.querySelector('a.button')!.getAttribute('href')).toBe(
      '/groups/3/attendance/2026-12-13',
    );
  });

  it('marks a cancelled session today and adds a make-up', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([
      {
        ...base,
        id: 1,
        name: 'صباح الأحد',
        schedules: [{ day: 0, startTime: '09:00:00', endTime: '10:30:00' }],
      },
      { ...base, id: 2, name: 'السبت فقط', schedules: [] },
    ]);
    const change: SessionChange = {
      id: 1,
      groupId: 1,
      groupName: 'صباح الأحد',
      date: '2026-12-13',
      kind: 1,
      reason: 'إجازة رسمية',
      startTime: null,
      endTime: null,
      replacesDate: null,
      createdByName: 'منى',
    };
    http.expectOne('/api/session-changes?from=2026-12-13&to=2026-12-13').flush([
      change,
      {
        ...change,
        id: 2,
        groupId: 2,
        kind: 2,
        reason: null,
        startTime: '12:00:00',
        endTime: '13:00:00',
      },
    ]);
    await harness.fixture.whenStable();
    const rows = Array.from(
      harness.routeNativeElement!.querySelectorAll('[aria-labelledby="today-title"] tbody tr'),
    );
    expect(rows.map((r) => r.querySelector('.pill')?.textContent?.trim())).toEqual([
      'ملغية',
      'تعويضية',
    ]);
    expect(rows[0].textContent).toContain('إجازة رسمية');
    expect(rows.map((r) => r.querySelector('a.button') !== null)).toEqual([false, true]);
  });

  it('lists today’s groups without the attendance link when attendance is off', async () => {
    useCentre(['billing']);
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([
      {
        ...base,
        id: 3,
        name: 'صباح الأحد',
        schedules: [{ day: 0, startTime: '09:00:00', endTime: '10:30:00' }],
      },
    ]);
    await harness.fixture.whenStable();
    const section = harness.routeNativeElement!.querySelector(
      'section[aria-labelledby="today-title"]',
    )!;
    expect(section.querySelector('tbody td')!.textContent!.trim()).toBe('صباح الأحد');
    expect(section.querySelector('a.button')).toBeNull();
  });

  it('names the day and offers the daily actions the centre has', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([]);
    await harness.fixture.whenStable();
    const page = harness.routeNativeElement!;
    expect(page.querySelector('h1')!.textContent!.trim()).toBe('الأحد، 13 ديسمبر 2026');
    const actions = Array.from(page.querySelectorAll('.page-header a')).map((a) => [
      a.textContent!.trim(),
      a.getAttribute('href'),
    ]);
    expect(actions).toEqual([
      ['طالب جديد', '/students/new'],
      ['تسجيل دفعة', '/payments/new'],
    ]);
  });

  it('leaves out the payment action when billing is off', async () => {
    useCentre(['attendance']);
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([]);
    await harness.fixture.whenStable();
    const links = Array.from(harness.routeNativeElement!.querySelectorAll('.page-header a'));
    expect(links.map((a) => a.textContent!.trim())).toEqual(['طالب جديد']);
  });

  it('says when no group meets today', async () => {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([]);
    flushMoney();
    await harness.fixture.whenStable();
    expect(harness.routeNativeElement!.querySelector('tbody td')!.textContent!.trim()).toBe(
      'لا توجد مجموعات اليوم.',
    );
  });

  async function renderHome() {
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([]);
    flushMoney();
    await harness.fixture.whenStable();
    return harness.routeNativeElement!;
  }

  /** A manager's money figures: answered when asked for (managers with billing only). */
  function flushMoney() {
    for (const r of http.match('/api/reports/daily')) {
      r.flush({ receivedPiasters: 125050 });
    }
    for (const r of http.match((req) => req.url === '/api/charges')) {
      r.flush({
        items: [],
        total: 9,
        page: 1,
        pageSize: 1,
        summary: { remainingPiasters: 300000 },
      });
    }
    for (const r of http.match('/api/reports/overdue/aging')) {
      r.flush({
        month: '2026-12-01',
        students: 4,
        remainingPiasters: 95000,
        buckets: [
          { age: 0, students: 3, amountPiasters: 60000 },
          { age: 1, students: 1, amountPiasters: 25000 },
          { age: 2, students: 0, amountPiasters: 0 },
          { age: 3, students: 1, amountPiasters: 10000 },
        ],
      });
    }
  }

  const figures = (page: HTMLElement) =>
    Array.from(page.querySelectorAll('.home-money .stat')).map((a) => [
      a.querySelector('.stat-label')!.textContent!.trim(),
      a.querySelector('.stat-value')!.textContent!.trim(),
      a.getAttribute('href'),
    ]);

  it('shows managers today’s takings, this month’s remainder and earlier months’ arrears', async () => {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([]);
    const month = http.expectOne((r) => r.url === '/api/charges');
    expect(month.request.params.get('month')).toBe('2026-12');
    month.flush({
      items: [],
      total: 9,
      page: 1,
      pageSize: 1,
      summary: { remainingPiasters: 300000 },
    });
    flushMoney();
    await harness.fixture.whenStable();
    expect(figures(harness.routeNativeElement!)).toEqual([
      ['المحصل اليوم', '1,250.50\u00a0ج.م', '/reports/daily'],
      ['الباقي من اشتراكات ديسمبر 2026', '3,000\u00a0ج.م', '/charges?status=1'],
      ['متأخرات الشهور السابقة', '350\u00a0ج.م', '/reports/overdue?minAge=1'],
    ]);
  });

  it('shows a dash for a figure that could not be read', async () => {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([]);
    http.expectOne('/api/reports/daily').flush(null, { status: 500, statusText: 'Server Error' });
    flushMoney();
    await harness.fixture.whenStable();
    expect(figures(harness.routeNativeElement!)[0][1]).toBe('—');
  });

  it('shows no money to employees, nor to managers when billing is off', async () => {
    await signInAs('Employee');
    expect((await renderHome()).querySelector('.home-money')).toBeNull();
    http.expectNone('/api/reports/daily');
    http.expectNone('/api/reports/overdue/aging');
  });

  it('asks for no money figures when billing is off', async () => {
    useCentre(['attendance']);
    await signInAs('Manager');
    expect((await renderHome()).querySelector('.home-money')).toBeNull();
  });

  const allow = (allowed: string[], switcher: boolean) =>
    TestBed.inject(ThemeService).configure({
      scope: 'alnoor',
      allowed,
      default: allowed[0],
      switcher,
    });

  it('lets managers choose among the designs the platform allows', async () => {
    allow(['tabler', 'urbix', 'sneat'], true);
    await signInAs('Manager');
    const page = await renderHome();
    expect(page.querySelector('app-theme-picker')).not.toBeNull();
    expect(page.querySelectorAll('button.theme-option').length).toBe(3);
  });

  it('has no picker when the switcher is off', async () => {
    allow(['tabler', 'urbix', 'sneat'], false);
    await signInAs('Manager');
    expect((await renderHome()).querySelector('app-theme-picker')).toBeNull();
  });

  it('has no picker when only one design is allowed', async () => {
    allow(['urbix'], true);
    await signInAs('Manager');
    expect((await renderHome()).querySelector('app-theme-picker')).toBeNull();
  });

  it('does not offer the looks to employees', async () => {
    allow(['tabler', 'urbix'], true);
    await signInAs('Employee');
    const page = await renderHome();
    expect(page.querySelector('app-theme-picker')).toBeNull();
  });
  it('puts the setup checklist above the counts for managers only', async () => {
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/');
    http
      .expectOne((r) => r.url === '/api/students')
      .flush({ items: [], total: 0, page: 1, pageSize: 1 });
    http.expectOne('/api/teachers').flush([]);
    http.expectOne('/api/groups').flush([]);
    flushMoney();
    http.expectOne('/api/setup').flush({
      steps: [
        { key: 'grades', done: true },
        { key: 'teacher', done: false },
      ],
      canHide: false,
      hidden: false,
    });
    await harness.fixture.whenStable();
    harness.fixture.detectChanges();
    const page = harness.routeNativeElement!;
    expect(page.querySelector('app-setup-checklist h2')!.textContent!.trim()).toBe(
      'ابدأ تجهيز السنتر',
    );
    expect(page.querySelector('app-setup-checklist + .home-stats')).not.toBeNull();
  });

  it('never asks employees for the setup checklist', async () => {
    await signInAs('Employee');
    expect((await renderHome()).querySelector('app-setup-checklist')).toBeNull();
    http.expectNone('/api/setup');
  });

  it('ends with the last six months for managers', async () => {
    await signInAs('Manager');
    expect((await renderHome()).querySelector('app-trend-chart')).not.toBeNull();
    expect(http.match('/api/reports/trend').length).toBe(1);
  });

  it('never asks for the last six months for employees', async () => {
    await signInAs('Employee');
    expect((await renderHome()).querySelector('app-trend-chart')).toBeNull();
    http.expectNone('/api/reports/trend');
  });

  it('leaves the last six months out when the plan does not have them', async () => {
    useCentre(['billing', 'attendance']);
    await signInAs('Manager');
    expect((await renderHome()).querySelector('app-trend-chart')).toBeNull();
    http.expectNone('/api/reports/trend');
  });

  it('leaves the last six months out when the centre has neither billing nor attendance', async () => {
    useCentre(['exams', 'trend']);
    await signInAs('Manager');
    expect((await renderHome()).querySelector('app-trend-chart')).toBeNull();
  });
});
