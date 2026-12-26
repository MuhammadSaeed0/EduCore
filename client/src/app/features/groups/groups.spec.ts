import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Group, SessionSummary } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { answerSessionChanges, choose, signInAs, type } from '../../testing/test-helpers';
import { GroupDetailPage } from './group-detail.page';
import { GroupFormPage } from './group-form.page';
import { GroupsPage } from './groups.page';
import { useCentre } from '../../testing/centre';

const subjects = [
  { id: 1, name: 'رياضيات', isActive: true },
  { id: 2, name: 'فيزياء', isActive: true },
];
const grades = [
  { id: 10, name: 'الصف الأول الثانوي', sortOrder: 10, isActive: true },
  { id: 11, name: 'الصف القديم', sortOrder: 20, isActive: false },
];
const teachers = [
  { id: 20, fullName: 'أحمد علي', phone: null, notes: null, isActive: true },
  { id: 21, fullName: 'مدرس سابق', phone: null, notes: null, isActive: false },
];
const group: Group = {
  id: 5,
  name: 'رياضيات أولى ثانوي',
  subjectId: 1,
  subjectName: 'رياضيات',
  gradeId: 10,
  gradeName: 'الصف الأول الثانوي',
  teacherId: 21,
  teacherName: 'مدرس سابق',
  monthlyFeePiasters: 30000,
  isActive: true,
  activeStudents: 2,
  schedules: [{ day: 6, startTime: '16:30:00', endTime: '18:00:00' }],
};

const sessions: SessionSummary[] = [
  { id: 3, date: '2026-12-10', present: 2, absent: 1, excused: 0, notes: 'الفصل الثالث' },
];

describe('groups pages', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'groups', component: GroupsPage },
          { path: 'groups/new', component: GroupFormPage },
          { path: 'groups/:id', component: GroupDetailPage },
          { path: 'groups/:id/edit', component: GroupFormPage },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.useRealTimers();
    answerSessionChanges();
    http.verify();
  });

  const get = (url: string, params = ''): TestRequest =>
    http.expectOne((r) => r.method === 'GET' && r.url === url && r.params.toString() === params);

  async function open(url: string): Promise<{ harness: RouterTestingHarness; el: HTMLElement }> {
    const harness = await RouterTestingHarness.create(url);
    return { harness, el: harness.routeNativeElement! };
  }

  describe('list', () => {
    async function openList(role: 'Manager' | 'Employee') {
      await signInAs(role);
      const page = await open('/groups');
      get('/api/subjects').flush(subjects);
      get('/api/grades').flush(grades);
      get('/api/teachers').flush(teachers);
      get('/api/groups').flush([group]);
      await page.harness.fixture.whenStable();
      return page;
    }

    it('shows groups with their schedule, fee in pounds and student count', async () => {
      const { el } = await openList('Employee');
      const cells = Array.from(el.querySelectorAll('tbody td')).map((td) => td.textContent!.trim());
      expect(cells).toEqual([
        'رياضيات أولى ثانوي',
        'رياضيات',
        'الصف الأول الثانوي',
        'مدرس سابق',
        'السبت 4:30\u00a0م - 6:00\u00a0م',
        '300\u00a0ج.م',
        '2',
      ]);
      expect(el.textContent).not.toContain('مجموعة جديدة');
    });

    it('shows the seats of a group with a limit, and marks a full one', async () => {
      await signInAs('Employee');
      const { harness, el } = await open('/groups');
      get('/api/subjects').flush(subjects);
      get('/api/grades').flush(grades);
      get('/api/teachers').flush(teachers);
      get('/api/groups').flush([
        { ...group, activeStudents: 18, capacity: 20 },
        { ...group, id: 6, activeStudents: 21, capacity: 20 },
      ]);
      await harness.fixture.whenStable();
      const seats = Array.from(el.querySelectorAll('tbody td:last-child'));
      expect(seats.map((td) => td.querySelector('bdi')!.textContent)).toEqual([
        '18 / 20',
        '21 / 20',
      ]);
      expect(seats.map((td) => td.querySelector('.pill')?.textContent)).toEqual([
        undefined,
        'مكتملة',
      ]);
    });

    it('offers a new group to managers', async () => {
      const { el } = await openList('Manager');
      expect(el.querySelector('a.button')!.textContent).toContain('مجموعة جديدة');
    });

    it('sends the chosen filters to the API', async () => {
      const { harness, el } = await openList('Employee');
      const [subject, , teacher] = Array.from(el.querySelectorAll('select'));

      choose(subject, 'فيزياء');
      get('/api/groups', 'subjectId=2').flush([]);
      choose(teacher, 'أحمد علي');
      get('/api/groups', 'subjectId=2&teacherId=20').flush([]);
      choose(subject, 'الكل');
      get('/api/groups', 'teacherId=20').flush([]);
      el.querySelector<HTMLInputElement>('input[type=checkbox]')!.click();
      get('/api/groups', 'teacherId=20&includeArchived=true').flush([]);
      await harness.fixture.whenStable();

      expect(el.querySelector('tbody td')!.textContent).toBe('لا توجد مجموعات.');
    });
  });

  describe('form', () => {
    async function openForm(url: string) {
      await signInAs('Manager');
      const page = await open(url);
      get('/api/subjects', 'includeArchived=true').flush(subjects);
      get('/api/grades', 'includeArchived=true').flush(grades);
      get('/api/teachers', 'includeArchived=true').flush(teachers);
      if (url.endsWith('/edit')) {
        get('/api/groups/5').flush(group);
      }
      await page.harness.fixture.whenStable();
      return page;
    }

    const options = (el: HTMLElement, id: string) =>
      Array.from(el.querySelectorAll<HTMLOptionElement>(`#${id} option`)).map((o) =>
        o.textContent!.trim(),
      );
    const submit = (el: HTMLElement) =>
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
    const fieldErrors = (el: HTMLElement) =>
      Array.from(el.querySelectorAll('.field-error')).map((p) => p.textContent);

    async function fillValid(el: HTMLElement) {
      type(el.querySelector<HTMLInputElement>('#group-name')!, 'فيزياء أولى');
      choose(el.querySelector<HTMLSelectElement>('#group-subject')!, 'فيزياء');
      choose(el.querySelector<HTMLSelectElement>('#group-grade')!, 'الصف الأول الثانوي');
      choose(el.querySelector<HTMLSelectElement>('#group-teacher')!, 'أحمد علي');
      type(el.querySelector<HTMLInputElement>('#group-fee')!, '275.5');
    }

    it('hides archived options from a new group', async () => {
      const { el } = await openForm('/groups/new');
      expect(options(el, 'group-grade')).toEqual(['اختر الصف', 'الصف الأول الثانوي']);
      expect(options(el, 'group-teacher')).toEqual(['اختر المدرس', 'أحمد علي']);
    });

    it('creates a group with the fee in piasters and full schedule times', async () => {
      const { harness, el } = await openForm('/groups/new');
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      await fillValid(el);
      Array.from(el.querySelectorAll('button'))
        .find((b) => b.textContent!.trim() === 'إضافة موعد')!
        .click();
      await harness.fixture.whenStable();
      submit(el);

      const create = http.expectOne((r) => r.method === 'POST' && r.url === '/api/groups');
      expect(create.request.body).toEqual({
        name: 'فيزياء أولى',
        subjectId: 2,
        gradeId: 10,
        teacherId: 20,
        monthlyFeePiasters: 27550,
        capacity: null,
        schedules: [{ day: 6, startTime: '16:00:00', endTime: '18:00:00' }],
      });
      create.flush({ ...group, id: 9 });
      expect(navigate).toHaveBeenCalledWith(['/groups', 9]);
    });

    it('sends the number of seats, and refuses one that is not a sensible number', async () => {
      const { harness, el } = await openForm('/groups/new');
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      await fillValid(el);
      const seats = el.querySelector<HTMLInputElement>('#group-capacity')!;
      for (const wrong of ['0', '1001', '2.5', 'كتير']) {
        type(seats, wrong);
        submit(el);
        await harness.fixture.whenStable();
        expect(fieldErrors(el)).toEqual([
          'اكتب عددًا صحيحًا من 1 إلى 1000، أو اترك الخانة فارغة لو العدد مفتوح.',
        ]);
      }

      type(seats, ' ٢٠ ');
      submit(el);
      const create = http.expectOne((r) => r.method === 'POST' && r.url === '/api/groups');
      expect(create.request.body.capacity).toBe(20);
      create.flush({ ...group, id: 9 });
      expect(navigate).toHaveBeenCalledWith(['/groups', 9]);
    });

    it('checks required fields, the amount and the times before sending', async () => {
      const { harness, el } = await openForm('/groups/new');
      submit(el);
      await harness.fixture.whenStable();
      expect(fieldErrors(el)).toEqual(Array(5).fill('هذا الحقل مطلوب.'));

      await fillValid(el);
      type(el.querySelector<HTMLInputElement>('#group-fee')!, '12.345');
      Array.from(el.querySelectorAll('button'))
        .find((b) => b.textContent!.trim() === 'إضافة موعد')!
        .click();
      await harness.fixture.whenStable();
      type(el.querySelector<HTMLInputElement>('.schedule-row input[type=time]')!, '19:00');
      submit(el);
      await harness.fixture.whenStable();

      expect(fieldErrors(el)).toEqual([
        'اكتب المبلغ بالجنيه، بحد أقصى رقمين بعد العلامة العشرية.',
        'وقت النهاية لازم يكون بعد وقت البداية.',
      ]);
      http.expectNone((r) => r.method === 'POST');
    });

    it('shows the server’s field errors', async () => {
      const { harness, el } = await openForm('/groups/new');
      await fillValid(el);
      submit(el);
      http
        .expectOne((r) => r.method === 'POST')
        .flush({ errors: { teacherId: ['archived'] } }, { status: 400, statusText: 'Bad Request' });
      await harness.fixture.whenStable();

      expect(fieldErrors(el)).toEqual(['العنصر المختار مؤرشف.']);
    });

    it('fills an existing group and keeps its archived teacher selectable', async () => {
      const { harness, el } = await openForm('/groups/5/edit');
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
      expect(el.querySelector<HTMLInputElement>('#group-fee')!.value).toBe('300');
      expect(options(el, 'group-teacher')).toEqual([
        'اختر المدرس',
        'أحمد علي',
        'مدرس سابق (مؤرشف)',
      ]);
      expect(el.querySelector<HTMLInputElement>('.schedule-row input[type=time]')!.value).toBe(
        '16:30',
      );

      submit(el);
      const update = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/groups/5');
      expect(update.request.body).toMatchObject({ teacherId: 21, monthlyFeePiasters: 30000 });
      expect(update.request.body.schedules).toEqual([
        { day: 6, startTime: '16:30:00', endTime: '18:00:00' },
      ]);
      update.flush(group);
      await harness.fixture.whenStable();
      expect(navigate).toHaveBeenCalledWith(['/groups', 5]);
    });
  });

  describe('detail', () => {
    async function openDetail(role: 'Manager' | 'Employee') {
      await signInAs(role);
      const page = await open('/groups/5');
      get('/api/groups/5').flush(group);
      get('/api/groups/5/sessions').flush(sessions);
      get('/api/groups/5/enrollments').flush([
        {
          id: 1,
          studentId: 7,
          studentName: 'سارة محمود',
          studentPhone: '01033333333',
          enrolledOn: '2026-10-01',
          leftOn: null,
        },
      ]);
      await page.harness.fixture.whenStable();
      return page;
    }

    it('shows the group and its students to employees, without manager actions', async () => {
      const { el } = await openDetail('Employee');
      expect(el.querySelector('h1')!.textContent).toContain('رياضيات أولى ثانوي');
      expect(el.querySelector('dl')!.textContent).toContain('300\u00a0ج.م');
      expect(el.querySelector('tbody td')!.textContent!.trim()).toBe('سارة محمود');
      expect(el.querySelector('tbody td:nth-child(3)')!.textContent).toBe('01/10/2026');
      expect(el.querySelector('.page-header')!.querySelector('.actions')).toBeNull();
    });

    it('lets managers archive after confirmation', async () => {
      const { harness, el } = await openDetail('Manager');
      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      Array.from(el.querySelectorAll('button'))
        .find((b) => b.textContent!.trim() === 'أرشفة')!
        .click();
      await harness.fixture.whenStable();

      http.expectOne('/api/groups/5/archive').flush({ ...group, isActive: false });
      await harness.fixture.whenStable();
      expect(el.querySelector('h1 .badge')!.textContent).toBe('مؤرشفة');
    });

    it('adds a student found by search and refreshes the count', async () => {
      const { harness, el } = await openDetail('Employee');
      vi.useFakeTimers();
      type(el.querySelector<HTMLInputElement>('#group-student-picker')!, 'كريم');
      vi.advanceTimersByTime(300);
      http
        .expectOne((r) => r.url === '/api/students')
        .flush({
          items: [
            {
              id: 8,
              fullName: 'كريم سعيد',
              phone: null,
              gradeId: 10,
              gradeName: 'الصف الأول الثانوي',
              guardianName: null,
              guardianPhone: null,
              isActive: true,
              activeGroups: 0,
            },
          ],
          total: 1,
          page: 1,
          pageSize: 10,
        });
      harness.detectChanges();
      el.querySelector<HTMLButtonElement>('.picker-option')!.click();
      vi.useRealTimers();

      const enroll = http.expectOne('/api/groups/5/enrollments');
      expect(enroll.request.method).toBe('POST');
      expect(enroll.request.body).toEqual({ studentId: 8, enrolledOn: null });
      enroll.flush({});
      get('/api/groups/5').flush({ ...group, activeStudents: 3 });
      get('/api/groups/5/enrollments').flush([]);
      await harness.fixture.whenStable();
      expect(el.querySelector('dl')!.textContent).toContain('3');
    });

    it('ends an enrollment with today when no date is picked', async () => {
      const { harness, el } = await openDetail('Employee');
      el.querySelector<HTMLButtonElement>('app-end-enrollment button')!.click();
      await harness.fixture.whenStable();
      el.querySelector<HTMLButtonElement>('app-end-enrollment button.danger')!.click();

      const end = http.expectOne('/api/groups/5/enrollments/1/end');
      expect(end.request.body).toEqual({ leftOn: '2026-12-13' });
      end.flush({});
      get('/api/groups/5').flush(group);
      get('/api/groups/5/enrollments').flush([]);
    });

    it('does not offer adding students to an archived group', async () => {
      await signInAs('Employee');
      const page = await open('/groups/5');
      get('/api/groups/5').flush({ ...group, isActive: false });
      get('/api/groups/5/enrollments').flush([]);
      get('/api/groups/5/sessions').flush(sessions);
      await page.harness.fixture.whenStable();
      expect(page.el.querySelector('app-student-picker')).toBeNull();
      expect(page.el.textContent).not.toContain('تسجيل حضور اليوم');
      // Recorded sheets stay reachable.
      expect(page.el.querySelector('a[href="/groups/5/attendance/2026-12-10"]')).not.toBeNull();
    });

    it('lists recent sessions and links to today’s sheet', async () => {
      const { el } = await openDetail('Employee');
      const section = el.querySelector('section[aria-labelledby="sessions-title"]')!;
      const cells = Array.from(section.querySelectorAll('tbody td')).map((td) =>
        td.textContent!.trim(),
      );
      expect(cells).toEqual(['10/12/2026', '2', '1', '0', 'الفصل الثالث']);
      const today = Array.from(section.querySelectorAll('a')).find(
        (a) => a.textContent!.trim() === 'تسجيل حضور اليوم',
      )!;
      expect(today.getAttribute('href')).toBe('/groups/5/attendance/2026-12-13');
    });

    it('hides sessions and asks for none when attendance is off', async () => {
      useCentre(['billing']);
      await signInAs('Employee');
      const page = await open('/groups/5');
      get('/api/groups/5').flush(group);
      get('/api/groups/5/enrollments').flush([]);
      await page.harness.fixture.whenStable();
      http.expectNone('/api/groups/5/sessions');
      expect(page.el.querySelector('section[aria-labelledby="sessions-title"]')).toBeNull();
    });

    it('loads students who left when asked', async () => {
      const { harness, el } = await openDetail('Employee');
      el.querySelector<HTMLInputElement>('input[type=checkbox]')!.click();
      get('/api/groups/5/enrollments', 'includeEnded=true').flush([]);
      await harness.fixture.whenStable();
      expect(el.querySelector('tbody td')!.textContent).toBe('لا يوجد طلاب في هذه المجموعة.');
    });
  });
});
