import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ThemeService } from '../../core/theme.service';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Group } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { signInAs } from '../../testing/test-helpers';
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

  afterEach(() => http.verify());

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
    await harness.fixture.whenStable();
    return harness.routeNativeElement!;
  }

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
});
