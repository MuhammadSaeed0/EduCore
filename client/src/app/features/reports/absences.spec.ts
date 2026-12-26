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
import { RouterTestingHarness } from '@angular/router/testing';
import { Observable, firstValueFrom, isObservable } from 'rxjs';
import { routes } from '../../app.routes';
import { AbsenceReport, Group } from '../../core/api/models';
import { Feature } from '../../core/features';
import { Clock } from '../../shared/clock';
import { whatsAppLink } from '../../shared/whatsapp-reminder';
import { useCentre } from '../../testing/centre';
import { choose, pickMonth, signInAs, exportList } from '../../testing/test-helpers';
import { AbsencesPage } from './absences.page';
import { reportsStartGuard } from './reports-start.guard';

const report: AbsenceReport = {
  month: '2026-12-01',
  minAbsences: 2,
  consecutive: 2,
  items: [
    {
      studentId: 7,
      fullName: 'سارة محمود',
      gradeName: 'الصف الأول الثانوي',
      guardianName: 'محمود علي',
      guardianPhone: '01012345678',
      phone: null,
      absent: 3,
      excused: 1,
      longestRun: 2,
      consecutive: true,
      lastPresentOn: '2026-12-10',
      groups: [
        { groupId: 5, groupName: 'رياضيات أولى', absent: 2, excused: 1, longestRun: 2 },
        { groupId: 6, groupName: 'فيزياء أولى', absent: 1, excused: 0, longestRun: 1 },
      ],
    },
    {
      studentId: 8,
      fullName: 'علي حسن',
      gradeName: 'الصف الأول الثانوي',
      guardianName: null,
      guardianPhone: '0223456789',
      phone: null,
      absent: 0,
      excused: 2,
      longestRun: 0,
      consecutive: false,
      lastPresentOn: null,
      groups: [{ groupId: 5, groupName: 'رياضيات أولى', absent: 0, excused: 2, longestRun: 0 }],
    },
  ],
};

const groups: Partial<Group>[] = [
  { id: 5, name: 'رياضيات أولى', isActive: true },
  { id: 6, name: 'فيزياء أولى', isActive: true },
  { id: 9, name: 'مؤرشفة', isActive: false },
];

describe('absence report', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'reports/absences', component: AbsencesPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-23' } },
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const url = (query = '') => `/api/reports/absences?month=2026-12${query}`;

  async function open() {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/reports/absences');
    http.expectOne('/api/groups').flush(groups);
    http.expectOne(url('&minAbsences=2')).flush(report);
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  it('opens on the long runs the bell tells about', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/reports/absences?consecutive=3');
    http.expectOne('/api/groups').flush(groups);
    http
      .expectOne(url('&minAbsences=2&consecutiveOnly=true&consecutive=3'))
      .flush({ ...report, consecutive: 3 });
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;
    expect(el.querySelector<HTMLInputElement>('#absences-consecutive')!.checked).toBe(true);
    expect(el.querySelector('.absences-note')!.textContent).toContain('3 حصص أو أكثر');
  });

  const cell = (row: Element, name: string) => row.querySelector(`td.${name}`)!.textContent!.trim();

  it('lists the month’s absences with the guardian to call or message', async () => {
    const { el } = await open();
    expect(el.querySelector('.tabs a.active')!.textContent!.trim()).toBe('الغياب');
    expect(el.querySelector('.counts')!.textContent!.trim()).toBe('طالبان في ديسمبر 2026');

    const first = el.querySelector('tr[data-student="7"]')!;
    expect(first.querySelector('a')!.getAttribute('href')).toBe('/students/7');
    expect(cell(first, 'absent')).toBe('3');
    expect(cell(first, 'excused')).toBe('1');
    expect(cell(first, 'run')).toBe('2 متتالية');
    expect(first.classList).toContain('consecutive');
    expect(cell(first, 'groups')).toBe('رياضيات أولى: 2 + 1 بعذر، فيزياء أولى: 1');
    expect(cell(first, 'last')).toBe('10/12/2026');
    expect(first.querySelector('.guardian-name')!.textContent).toBe('محمود علي');
    expect(first.querySelector('a.tel')!.getAttribute('href')).toBe('tel:01012345678');
    expect(first.querySelector('app-whatsapp-reminder button')!.getAttribute('aria-label')).toBe(
      'تذكير ولي أمر سارة محمود بالغياب على واتساب',
    );

    // Only excused, a landline: nothing to send.
    const second = el.querySelector('tr[data-student="8"]')!;
    expect(cell(second, 'run')).toBe('لا');
    expect(cell(second, 'last')).toBe('لم يحضر بعد');
    expect(second.querySelector('app-whatsapp-reminder')).toBeNull();

    // Archived groups are not offered.
    expect(
      Array.from(el.querySelectorAll('#absences-group option')).map((o) => o.textContent!.trim()),
    ).toEqual(['كل المجموعات', 'رياضيات أولى', 'فيزياء أولى']);
  });

  it('asks the server again for each filter and month', async () => {
    const { harness, el } = await open();
    choose(el.querySelector<HTMLSelectElement>('#absences-group')!, 'فيزياء أولى');
    http.expectOne(url('&groupId=6&minAbsences=2')).flush({ ...report, items: [] });
    choose(el.querySelector<HTMLSelectElement>('#absences-min')!, 'مرة أو أكثر');
    http.expectOne(url('&groupId=6&minAbsences=1')).flush({ ...report, items: [] });
    el.querySelector<HTMLInputElement>('#absences-consecutive')!.click();
    http
      .expectOne(url('&groupId=6&minAbsences=1&consecutiveOnly=true'))
      .flush({ ...report, items: [] });
    await harness.fixture.whenStable();
    expect(el.querySelector('tbody td')!.textContent!.trim()).toBe(
      'لا يوجد طلاب بهذا القدر من الغياب في هذا الشهر.',
    );
    expect(el.querySelector('.counts')!.textContent!.trim()).toBe('');

    pickMonth(el.querySelector('app-month-picker')!, '2026-11');
    http
      .expectOne('/api/reports/absences?month=2026-11&groupId=6&minAbsences=1&consecutiveOnly=true')
      .flush({ ...report, month: '2026-11-01' });
  });

  it('exports the report with the filters shown to Excel', async () => {
    const { harness, el } = await open();
    choose(el.querySelector<HTMLSelectElement>('#absences-group')!, 'فيزياء أولى');
    http.expectOne(url('&groupId=6&minAbsences=2')).flush({ ...report, items: [] });
    await harness.fixture.whenStable();
    await exportList(el, '/api/reports/absences/export?month=2026-12&groupId=6&minAbsences=2');
  });

  it('opens WhatsApp with the absence message built by the server', async () => {
    const tab = { opener: {} as unknown, location: { href: '' }, close: vi.fn() };
    vi.spyOn(window, 'open').mockReturnValue(tab as unknown as Window);
    const { harness, el } = await open();
    el.querySelector<HTMLButtonElement>(
      'tr[data-student="7"] app-whatsapp-reminder button',
    )!.click();
    const request = http.expectOne((r) => r.url === '/api/students/7/absence-reminder');
    expect(request.request.method).toBe('POST');
    expect(request.request.params.get('month')).toBe('2026-12');
    request.flush({ phone: '201012345678', text: 'غاب 3 حصص', absent: 3 });
    await harness.fixture.whenStable();
    expect(tab.location.href).toBe(whatsAppLink('201012345678', 'غاب 3 حصص'));
  });

  it('shows only the absence tab when billing is off', async () => {
    useCentre([Feature.attendance]);
    const { el } = await open();
    expect(Array.from(el.querySelectorAll('.tabs a')).map((a) => a.textContent!.trim())).toEqual([
      'الغياب',
    ]);
  });
});

describe('absence report routes', () => {
  function find(list: Route[], path: string): Route | undefined {
    for (const route of list) {
      if (route.path === path && route.canActivate) {
        return route;
      }
      const child = route.children && find(route.children, path);
      if (child) {
        return child;
      }
    }
    return undefined;
  }

  async function run(guard: CanActivateFn): Promise<boolean | UrlTree> {
    const value = TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    );
    return isObservable(value)
      ? await firstValueFrom(value as Observable<boolean | UrlTree>)
      : ((await value) as boolean | UrlTree);
  }

  async function allowed(path: string): Promise<boolean> {
    for (const guard of find(routes, path)!.canActivate as CanActivateFn[]) {
      if ((await run(guard)) !== true) {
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

  // The centre is looked up once per page load, so one setting per test.
  it('opens with attendance alone', async () => {
    await signInAs('Employee');
    useCentre([Feature.attendance]);
    expect(await allowed('reports/absences')).toBe(true);
  });

  it('does not open without attendance', async () => {
    await signInAs('Employee');
    useCentre([Feature.billing]);
    expect(await allowed('reports/absences')).toBe(false);
  });

  it('starts the reports on what is owed when billing is on', async () => {
    await signInAs('Employee');
    useCentre([Feature.billing, Feature.attendance]);
    expect(String(await run(reportsStartGuard))).toBe('/reports/overdue');
    expect(find(routes, 'reports')!.canActivate).toEqual([reportsStartGuard]);
  });

  it('starts the reports on absences without billing', async () => {
    await signInAs('Employee');
    useCentre([Feature.attendance]);
    expect(String(await run(reportsStartGuard))).toBe('/reports/absences');
  });
});
