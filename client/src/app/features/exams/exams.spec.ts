import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  CanActivateFn,
  Route,
  Router,
  RouterStateSnapshot,
  UrlTree,
  provideRouter,
} from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Observable, firstValueFrom, isObservable } from 'rxjs';
import { routes } from '../../app.routes';
import { ExamSheet, ExamSummary, parseScore } from '../../core/api/exams.api';
import { Group } from '../../core/api/models';
import { Feature } from '../../core/features';
import { describeAudit } from '../../shared/audit';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { useCentre } from '../../testing/centre';
import { choose, signInAs, type } from '../../testing/test-helpers';
import { ExamSheetPage } from './exam-sheet.page';
import { ExamsPage } from './exams.page';

const groups = [
  { id: 5, name: 'رياضيات أولى' },
  { id: 6, name: 'فيزياء أولى' },
] as Group[];

const summaries: ExamSummary[] = [
  {
    id: 9,
    groupId: 5,
    groupName: 'رياضيات أولى',
    title: 'الباب الأول',
    heldOn: '2026-12-01',
    maxScore: 20,
    sat: 2,
    absent: 1,
    average: 15.25,
  },
  {
    id: 8,
    groupId: 6,
    groupName: 'فيزياء أولى',
    title: 'امتحان قصير',
    heldOn: '2026-11-20',
    maxScore: 10,
    sat: 0,
    absent: 0,
    average: null,
  },
];

const sheet: ExamSheet = {
  id: 9,
  groupId: 5,
  groupName: 'رياضيات أولى',
  title: 'الباب الأول',
  heldOn: '2026-12-01',
  maxScore: 20,
  students: [
    { studentId: 1, studentName: 'أحمد', score: 18.5, isAbsent: false },
    { studentId: 2, studentName: 'بسمة', score: null, isAbsent: true },
    { studentId: 3, studentName: 'ريم', score: null, isAbsent: false },
  ],
};

describe('exams', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'exams', component: ExamsPage },
          { path: 'exams/:id', component: ExamSheetPage },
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

  const button = (el: Element, text: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text);
  const cells = (row: Element) =>
    Array.from(row.querySelectorAll('td')).map((c) => c.textContent!.trim());

  describe('list', () => {
    async function open() {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/exams');
      http.expectOne('/api/groups').flush(groups);
      http
        .expectOne('/api/exams?pageSize=200')
        .flush({ items: summaries, total: 2, page: 1, pageSize: 200 });
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    it('lists exams with how they went, and filters by group', async () => {
      const { harness, el } = await open();
      expect(cells(el.querySelector('table.exams tr[data-exam="9"]')!)).toEqual([
        'الباب الأول',
        'رياضيات أولى',
        '01/12/2026',
        '20',
        '2',
        '1',
        '15.25',
      ]);
      expect(cells(el.querySelector('tr[data-exam="8"]')!)[6]).toBe('—');
      expect(el.querySelector('tr[data-exam="9"] a')!.getAttribute('href')).toBe('/exams/9');

      choose(el.querySelector<HTMLSelectElement>('#exams-filter')!, 'فيزياء أولى');
      http
        .expectOne('/api/exams?pageSize=200&groupId=6')
        .flush({ items: [], total: 0, page: 1, pageSize: 200 });
      await harness.fixture.whenStable();
      expect(el.textContent).toContain('لا توجد امتحانات بعد.');
    });

    it('sets up an exam and opens its marks sheet', async () => {
      const { harness, el } = await open();
      expect(el.querySelector<HTMLInputElement>('#exam-date')!.value).toBe('13/12/2026');
      choose(el.querySelector<HTMLSelectElement>('#exam-group')!, 'رياضيات أولى');
      type(el.querySelector<HTMLInputElement>('#exam-title')!, '  الباب الأول ');
      type(el.querySelector<HTMLInputElement>('#exam-max')!, '٢٥٫٥');
      await harness.fixture.whenStable();
      button(el, 'إضافة الامتحان')!.click();

      const post = http.expectOne((r) => r.method === 'POST' && r.url === '/api/exams');
      expect(post.request.body).toEqual({
        groupId: 5,
        title: 'الباب الأول',
        heldOn: '2026-12-13',
        maxScore: 25.5,
      });
      post.flush(sheet, { status: 201, statusText: 'Created' });
      await harness.fixture.whenStable();
      http.expectOne('/api/exams/9').flush(sheet);
      expect(TestBed.inject(Router).url).toBe('/exams/9');
    });

    it('checks the full mark and shows what the server refused', async () => {
      const { harness, el } = await open();
      type(el.querySelector<HTMLInputElement>('#exam-max')!, '0');
      await harness.fixture.whenStable();
      button(el, 'إضافة الامتحان')!.click();
      await harness.fixture.whenStable();
      expect(el.querySelector('#exam-max ~ app-field-errors')!.textContent).toContain(
        'القيمة خارج النطاق المسموح.',
      );

      type(el.querySelector<HTMLInputElement>('#exam-max')!, '20');
      await harness.fixture.whenStable();
      button(el, 'إضافة الامتحان')!.click();
      const post = http.expectOne('/api/exams');
      expect(post.request.body.groupId).toBeNull();
      post.flush(
        { errors: { groupId: ['required'], title: ['required'] } },
        { status: 400, statusText: 'Bad Request' },
      );
      await harness.fixture.whenStable();
      expect(el.querySelector('#exam-group ~ app-field-errors')!.textContent!.trim()).not.toBe('');
      expect(el.querySelector('#exam-title ~ app-field-errors')!.textContent!.trim()).not.toBe('');
    });
  });

  describe('sheet', () => {
    async function open(role: 'Manager' | 'Employee' = 'Employee', value: ExamSheet = sheet) {
      await signInAs(role);
      const harness = await RouterTestingHarness.create('/exams/9');
      http.expectOne('/api/exams/9').flush(value);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    const score = (el: Element, id: number) =>
      el.querySelector<HTMLInputElement>(`tr[data-student="${id}"] input.score`)!;
    const absent = (el: Element, id: number) =>
      el.querySelector<HTMLInputElement>(`tr[data-student="${id}"] input.absent`)!;

    it('shows each student’s mark or absence', async () => {
      const { el } = await open();
      expect(el.querySelector('h1')!.textContent).toContain('الباب الأول');
      expect(el.querySelector('dd.max')!.textContent).toBe('20');
      expect(score(el, 1).value).toBe('18.5');
      expect(score(el, 2).disabled).toBe(true);
      expect(absent(el, 2).checked).toBe(true);
      expect(score(el, 3).value).toBe('');
      expect(el.querySelector('.counts')!.textContent!.replace(/\s+/g, ' ').trim()).toBe(
        'حضر 1 · غاب 1 · بدون درجة 1',
      );
    });

    it('saves marks and absences, leaving out students without either', async () => {
      const { harness, el } = await open();
      type(score(el, 1), '١٩٫٢٥');
      absent(el, 3).click();
      await harness.fixture.whenStable();
      absent(el, 2).click();
      await harness.fixture.whenStable();
      expect(score(el, 2).disabled).toBe(false);
      const page = harness.routeDebugElement!.componentInstance as ExamSheetPage;
      expect(page.hasUnsavedChanges()).toBe(true);

      button(el, 'حفظ الدرجات')!.click();
      const put = http.expectOne('/api/exams/9/results');
      expect(put.request.method).toBe('PUT');
      expect(put.request.body).toEqual({
        results: [
          { studentId: 1, score: 19.25, isAbsent: false },
          { studentId: 3, score: null, isAbsent: true },
        ],
      });
      put.flush({
        ...sheet,
        students: [
          { studentId: 1, studentName: 'أحمد', score: 19.25, isAbsent: false },
          { studentId: 2, studentName: 'بسمة', score: null, isAbsent: false },
          { studentId: 3, studentName: 'ريم', score: null, isAbsent: true },
        ],
      });
      await harness.fixture.whenStable();
      expect(el.querySelector('[role=status]')!.textContent).toBe('تم حفظ الدرجات.');
      expect(page.hasUnsavedChanges()).toBe(false);
    });

    it('clears the mark of a student marked absent', async () => {
      const { harness, el } = await open();
      absent(el, 1).click();
      await harness.fixture.whenStable();
      absent(el, 1).click();
      await harness.fixture.whenStable();
      expect(score(el, 1).value).toBe('');
      expect(score(el, 1).disabled).toBe(false);
    });

    it('refuses a mark above the full mark before sending', async () => {
      const { harness, el } = await open();
      type(score(el, 3), '21');
      await harness.fixture.whenStable();
      button(el, 'حفظ الدرجات')!.click();
      await harness.fixture.whenStable();
      expect(el.querySelector('tr[data-student="3"]')!.classList).toContain('invalid');
      expect(el.querySelector('[role=alert]')!.textContent).toContain('من 0 إلى 20');

      type(score(el, 3), '20');
      await harness.fixture.whenStable();
      button(el, 'حفظ الدرجات')!.click();
      http
        .expectOne('/api/exams/9/results')
        .flush(
          { errors: { results: ['not_enrolled'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      await harness.fixture.whenStable();
      expect(el.querySelector('[role=alert]')!.textContent).toContain('لم يكن في المجموعة');
    });

    it('asks to try again when the sheet was saved by someone else at the same moment', async () => {
      const { harness, el } = await open();
      type(score(el, 3), '15');
      await harness.fixture.whenStable();
      button(el, 'حفظ الدرجات')!.click();
      http
        .expectOne('/api/exams/9/results')
        .flush({ errors: { results: ['busy'] } }, { status: 409, statusText: 'Conflict' });
      await harness.fixture.whenStable();
      expect(el.querySelector('[role=alert]')!.textContent).toContain('في نفس اللحظة');
      const page = harness.routeDebugElement!.componentInstance as ExamSheetPage;
      expect(page.hasUnsavedChanges()).toBe(true);
    });

    it('waits for the exam day before taking marks', async () => {
      const { el } = await open('Employee', { ...sheet, heldOn: '2026-12-20' });
      expect(el.textContent).toContain('لا يمكن تسجيل الدرجات قبل يوم الامتحان.');
      expect(el.querySelector('table.marks')).toBeNull();
    });

    it('changes the exam and shows why the server refused', async () => {
      const { harness, el } = await open();
      button(el, 'تعديل')!.click();
      await harness.fixture.whenStable();
      expect(el.querySelector<HTMLInputElement>('#edit-title')!.value).toBe('الباب الأول');
      type(el.querySelector<HTMLInputElement>('#edit-title')!, '  الباب الأول ');
      type(el.querySelector<HTMLInputElement>('#edit-max')!, '15');
      await harness.fixture.whenStable();
      button(el, 'حفظ')!.click();
      const put = http.expectOne('/api/exams/9');
      expect(put.request.body).toEqual({
        groupId: 5,
        title: 'الباب الأول',
        heldOn: '2026-12-01',
        maxScore: 15,
      });
      put.flush(
        { errors: { maxScore: ['below_scores'] } },
        { status: 400, statusText: 'Bad Request' },
      );
      await harness.fixture.whenStable();
      expect(el.querySelector('#edit-max ~ app-field-errors')!.textContent).toContain(
        'توجد درجات أعلى من الدرجة النهائية الجديدة.',
      );

      type(el.querySelector<HTMLInputElement>('#edit-max')!, '25');
      await harness.fixture.whenStable();
      button(el, 'حفظ')!.click();
      http.expectOne('/api/exams/9').flush({ ...sheet, maxScore: 25 });
      await harness.fixture.whenStable();
      expect(el.querySelector('.edit-exam')).toBeNull();
      expect(el.querySelector('dd.max')!.textContent).toBe('25');
    });

    it('hides deleting from employees', async () => {
      const { el } = await open('Employee');
      expect(button(el, 'حذف')).toBeUndefined();
      expect(button(el, 'تعديل')).toBeDefined();
    });

    it('lets a manager delete, after confirming', async () => {
      const { harness, el } = await open('Manager');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValueOnce(false);
      button(el, 'حذف')!.click();
      await harness.fixture.whenStable();
      expect(ask).toHaveBeenCalled();
      http.expectNone('/api/exams/9');

      ask.mockResolvedValueOnce(true);
      button(el, 'حذف')!.click();
      await harness.fixture.whenStable();
      const del = http.expectOne((r) => r.method === 'DELETE');
      expect(del.request.url).toBe('/api/exams/9');
      del.flush(null, { status: 204, statusText: 'No Content' });
      await harness.fixture.whenStable();
      http.expectOne('/api/groups').flush(groups);
      http
        .expectOne('/api/exams?pageSize=200')
        .flush({ items: [], total: 0, page: 1, pageSize: 200 });
      expect(TestBed.inject(Router).url).toBe('/exams');
    });
  });
});

describe('parseScore', () => {
  it('reads marks with up to two decimals, in either digits', () => {
    expect(parseScore(' 18.5 ')).toBe(18.5);
    expect(parseScore('١٩٫٢٥')).toBe(19.25);
    expect(parseScore('0')).toBe(0);
    expect(parseScore('10.125')).toBeNull();
    expect(parseScore('-1')).toBeNull();
    expect(parseScore('')).toBeNull();
  });
});

describe('exams routes', () => {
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

  it('opens for employees when the centre has exams on', async () => {
    await signInAs('Employee');
    useCentre([Feature.exams]);
    expect(await allowed('exams')).toBe(true);
    expect(await allowed('exams/:id')).toBe(true);
  });

  it('stays closed when the centre has exams off', async () => {
    await signInAs('Manager');
    useCentre([Feature.attendance]);
    expect(await allowed('exams')).toBe(false);
    expect(await allowed('exams/:id')).toBe(false);
  });
});

describe('exam audit descriptions', () => {
  const entry = (action: string, details: object) => ({
    id: 1,
    createdAtUtc: '2026-12-13T10:00:00Z',
    actorName: 'المدير',
    byPlatform: false,
    action,
    entityType: 'exam',
    entityRef: '9',
    details: JSON.stringify(details),
  });

  it('describes exams and their marks', () => {
    const exam = { group: 'رياضيات', title: 'الباب الأول', heldOn: '2026-12-01', maxScore: 20 };
    expect(describeAudit(entry('exams.created', exam))).toBe(
      'الباب الأول، رياضيات، يوم 01/12/2026، من 20',
    );
    expect(describeAudit(entry('exams.updated', { ...exam, maxScore: 25.5 }))).toBe(
      'الباب الأول، رياضيات، يوم 01/12/2026، من 25.5',
    );
    expect(
      describeAudit(
        entry('exams.results_saved', { group: 'رياضيات', title: 'الباب الأول', sat: 2, absent: 1 }),
      ),
    ).toBe('الباب الأول، رياضيات: حضر 2 وغاب 1');
    expect(describeAudit(entry('exams.deleted', { ...exam, results: 3 }))).toBe(
      'الباب الأول، رياضيات، ومعه 3 نتائج',
    );
  });
});
