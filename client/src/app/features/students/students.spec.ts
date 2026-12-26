import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Clock } from '../../shared/clock';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import {
  Charge,
  Student,
  StudentAttendanceItem,
  StudentBalance,
  StudentListItem,
} from '../../core/api/models';
import { ConfirmService } from '../../shared/confirm';
import { formatDate } from '../../shared/format';
import { choose, signInAs, type, exportList } from '../../testing/test-helpers';
import { StudentDetailPage } from './student-detail.page';
import { StudentFormPage } from './student-form.page';
import { StudentsPage } from './students.page';
import { StudentExamItem } from '../../core/api/exams.api';
import { Feature } from '../../core/features';
import { allFeatures, useCentre } from '../../testing/centre';

const grades = [
  { id: 10, name: 'الصف الأول الثانوي', sortOrder: 10, isActive: true },
  { id: 11, name: 'الصف القديم', sortOrder: 20, isActive: false },
];
const groups = [
  { id: 5, name: 'رياضيات أولى', teacherName: 'أحمد علي', isActive: true },
  { id: 6, name: 'فيزياء أولى', teacherName: 'منى حسن', isActive: true },
];
const listItem = (id: number, fullName: string): StudentListItem => ({
  id,
  fullName,
  phone: '01011111111',
  gradeId: 10,
  gradeName: 'الصف الأول الثانوي',
  guardianName: 'محمود',
  guardianPhone: '01222222222',
  isActive: true,
  activeGroups: 1,
});
const student: Student = {
  id: 7,
  fullName: 'سارة محمود',
  phone: null,
  gradeId: 11,
  gradeName: 'الصف القديم',
  guardianName: 'محمود',
  guardianPhone: '01222222222',
  guardianRelation: 'الأب',
  school: null,
  notes: null,
  joinedOn: '2026-09-01',
  isActive: true,
  enrollments: [
    { id: 1, groupId: 5, groupName: 'رياضيات أولى', enrolledOn: '2026-09-15', leftOn: null },
    { id: 2, groupId: 6, groupName: 'فيزياء أولى', enrolledOn: '2026-09-15', leftOn: '2026-11-30' },
  ],
};

const attendance: StudentAttendanceItem[] = [
  { sessionId: 2, groupId: 5, groupName: 'رياضيات أولى', date: '2026-12-10', status: 2 },
  { sessionId: 1, groupId: 5, groupName: 'رياضيات أولى', date: '2026-12-03', status: 1 },
];

const charge = (id: number, month: string, net: number, paid: number): Charge => ({
  id,
  studentId: 7,
  studentName: 'سارة محمود',
  groupId: 5,
  groupName: 'رياضيات أولى',
  month,
  amountPiasters: net,
  discountPiasters: 0,
  discountReason: null,
  netPiasters: net,
  paidPiasters: paid,
  remainingPiasters: net - paid,
});

const balance: StudentBalance = {
  studentId: 7,
  studentName: 'سارة محمود',
  netPiasters: 90000,
  paidPiasters: 40000,
  duePiasters: 20000,
  upcomingPiasters: 30000,
  charges: [
    charge(3, '2027-01-01', 30000, 0),
    charge(1, '2026-11-01', 30000, 30000),
    charge(2, '2026-12-01', 30000, 10000),
  ],
  recentPayments: [
    {
      id: 11,
      receiptNumber: 12,
      studentId: 7,
      studentName: 'سارة محمود',
      amountPiasters: 10000,
      paidOn: '2026-12-02',
      method: 1,
      recordedByName: 'موظف',
      isVoided: true,
      refundedPiasters: 0,
    },
  ],
  siblings: [],
  moreSiblings: false,
  familyDuePiasters: 20000,
  siblingDiscount: null,
};

describe('student pages', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'students', component: StudentsPage },
          { path: 'students/new', component: StudentFormPage },
          { path: 'students/:id', component: StudentDetailPage },
          { path: 'students/:id/edit', component: StudentFormPage },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.useRealTimers();
    http.verify();
  });

  const studentsRequest = (params = 'pageSize=50'): TestRequest =>
    http.expectOne((r) => r.url === '/api/students' && r.params.toString() === params);
  const page = (items: StudentListItem[], total = items.length, p = 1) => ({
    items,
    total,
    page: p,
    pageSize: 50,
  });

  describe('list', () => {
    function openList() {
      const fixture = TestBed.createComponent(StudentsPage);
      fixture.detectChanges();
      http.expectOne('/api/grades').flush(grades);
      http.expectOne('/api/groups').flush(groups);
      return fixture;
    }

    it('shows students and pages through them', async () => {
      const fixture = openList();
      studentsRequest('page=1&pageSize=50').flush(page([listItem(1, 'أحمد')], 120));
      await fixture.whenStable();
      const el = fixture.nativeElement as HTMLElement;

      expect(el.querySelector('tbody td a')!.textContent).toBe('أحمد');
      const cells = Array.from(el.querySelectorAll('tbody tr:first-child td'));
      expect(cells[0].querySelector('.sub')!.textContent).toBe('الصف الأول الثانوي');
      expect(cells[1].textContent!.replace(/[^\S\u00a0]+/g, ' ').trim()).toBe('محمود 01222222222');
      expect(cells[4].querySelector('.pill')!.textContent).toBe('نشط');
      expect(cells.map((c) => c.getAttribute('data-label'))).toEqual([
        'الطالب',
        'ولي الأمر',
        'موبايل الطالب',
        'المجموعات الحالية',
        'الحالة',
      ]);
      expect(el.querySelector('.pager span')!.textContent).toContain('صفحة 1 من 3');
      expect(el.querySelector('.list-footer')!.textContent).toContain('يعرض 1–50 من 120 طالبًا');
      const [previous, next] = Array.from(el.querySelectorAll<HTMLButtonElement>('.pager button'));
      expect(previous.disabled).toBe(true);

      next.click();
      studentsRequest('page=2&pageSize=50').flush(page([listItem(2, 'بسمة')], 120, 2));
      await fixture.whenStable();
      expect(el.querySelector('tbody td a')!.textContent).toBe('بسمة');
    });

    it('searches after typing stops and goes back to the first page', async () => {
      vi.useFakeTimers();
      const fixture = openList();
      studentsRequest('page=1&pageSize=50').flush(page([], 0));
      const search = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>(
        'input[type=search]',
      )!;

      type(search, 'سا');
      vi.advanceTimersByTime(100);
      type(search, 'سارة');
      vi.advanceTimersByTime(299);
      http.expectNone((r) => r.url === '/api/students');
      vi.advanceTimersByTime(1);

      studentsRequest('search=%D8%B3%D8%A7%D8%B1%D8%A9&page=1&pageSize=50').flush(page([]));
    });

    it('ignores the answer of an older request', async () => {
      const fixture = openList();
      const first = studentsRequest('page=1&pageSize=50');
      const [grade] = Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('select'));
      fixture.detectChanges();
      choose(grade, 'الصف الأول الثانوي');

      expect(first.cancelled).toBe(true);
      studentsRequest('gradeId=10&page=1&pageSize=50').flush(page([listItem(3, 'كريم')]));
      await fixture.whenStable();
      expect((fixture.nativeElement as HTMLElement).querySelector('tbody td a')!.textContent).toBe(
        'كريم',
      );
    });

    it('filters by group and shows archived students on request', async () => {
      const fixture = openList();
      studentsRequest('page=1&pageSize=50').flush(page([]));
      await fixture.whenStable();
      const el = fixture.nativeElement as HTMLElement;

      const chip = (text: string) =>
        Array.from(el.querySelectorAll<HTMLButtonElement>('.chips button')).find(
          (b) => b.textContent!.trim() === text,
        )!;
      expect(chip('كل المجموعات').getAttribute('aria-pressed')).toBe('true');
      chip('فيزياء أولى').click();
      studentsRequest('groupId=6&page=1&pageSize=50').flush(page([]));
      await fixture.whenStable();
      expect(chip('فيزياء أولى').getAttribute('aria-pressed')).toBe('true');
      expect(chip('كل المجموعات').getAttribute('aria-pressed')).toBe('false');
      el.querySelector<HTMLInputElement>('input[type=checkbox]')!.click();
      studentsRequest('groupId=6&page=1&pageSize=50&includeArchived=true').flush(page([]));
      await fixture.whenStable();

      // The export asks for every page of the same filters.
      await exportList(el, '/api/students/export?groupId=6&includeArchived=true');
    });

    it('keeps the group chips to one scrolling row on phones, and everywhere with many groups', async () => {
      const fixture = TestBed.createComponent(StudentsPage);
      fixture.detectChanges();
      http.expectOne('/api/grades').flush(grades);
      const many = Array.from({ length: 13 }, (_, i) => ({
        ...groups[0],
        id: 100 + i,
        name: `مجموعة ${i + 1}`,
        isActive: true,
      }));
      http.expectOne('/api/groups').flush(many);
      studentsRequest('page=1&pageSize=50').flush(page([]));
      await fixture.whenStable();
      const row = (fixture.nativeElement as HTMLElement).querySelector('.chips')!;
      expect(row.classList).toContain('scroll-row');
      expect(row.classList).toContain('one-row');
      expect(row.getAttribute('role')).toBe('group');
      expect(row.querySelectorAll('button[aria-pressed]').length).toBe(14);
    });
  });

  describe('form', () => {
    const submit = (el: HTMLElement) =>
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
    const fieldErrors = (el: HTMLElement) =>
      Array.from(el.querySelectorAll('.field-error')).map((p) => p.textContent);

    it('creates a student, sending empty fields as null', async () => {
      const harness = await RouterTestingHarness.create('/students/new');
      http.expectOne('/api/grades?includeArchived=true').flush(grades);
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

      const options = Array.from(el.querySelectorAll('#student-grade option')).map((o) =>
        o.textContent!.trim(),
      );
      expect(options).toEqual(['اختر الصف', 'الصف الأول الثانوي']);

      type(el.querySelector<HTMLInputElement>('#student-name')!, 'سارة محمود');
      choose(el.querySelector<HTMLSelectElement>('#student-grade')!, 'الصف الأول الثانوي');
      type(el.querySelector<HTMLInputElement>('#guardian-phone')!, ' 01222222222 ');
      submit(el);

      // The guardian's phone is not compared: brothers and sisters share it.
      http.expectOne((r) => r.url === '/api/students/similar' && !r.params.has('phone')).flush([]);
      const create = http.expectOne((r) => r.method === 'POST' && r.url === '/api/students');
      expect(create.request.body).toEqual({
        fullName: 'سارة محمود',
        phone: null,
        gradeId: 10,
        guardianName: null,
        guardianPhone: '01222222222',
        guardianRelation: null,
        school: null,
        notes: null,
        joinedOn: TestBed.inject(Clock).today(),
      });
      create.flush({ ...student, id: 12 });
      expect(navigate).toHaveBeenCalledWith(['/students', 12]);
    });

    it('requires a name and a grade, and shows the server’s field errors', async () => {
      const harness = await RouterTestingHarness.create('/students/new');
      http.expectOne('/api/grades?includeArchived=true').flush(grades);
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;

      submit(el);
      await harness.fixture.whenStable();
      expect(fieldErrors(el)).toEqual(['هذا الحقل مطلوب.', 'هذا الحقل مطلوب.']);

      type(el.querySelector<HTMLInputElement>('#student-name')!, 'سارة');
      choose(el.querySelector<HTMLSelectElement>('#student-grade')!, 'الصف الأول الثانوي');
      type(el.querySelector<HTMLInputElement>('#student-phone')!, '123');
      submit(el);
      http.expectOne((r) => r.url === '/api/students/similar').flush([]);
      http
        .expectOne((r) => r.method === 'POST')
        .flush(
          { errors: { phone: ['invalid_phone'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      await harness.fixture.whenStable();
      expect(fieldErrors(el)).toEqual(['رقم الموبايل غير صحيح.']);
    });

    describe('possible duplicates', () => {
      const twin = {
        id: 4,
        fullName: 'أحمد على',
        phone: '01011111111',
        gradeName: 'الصف الأول الثانوي',
        isActive: false,
        sameName: true,
        samePhone: true,
      };

      async function fill() {
        const harness = await RouterTestingHarness.create('/students/new');
        http.expectOne('/api/grades?includeArchived=true').flush(grades);
        await harness.fixture.whenStable();
        const el = harness.routeNativeElement!;
        type(el.querySelector<HTMLInputElement>('#student-name')!, ' احمد علي ');
        type(el.querySelector<HTMLInputElement>('#student-phone')!, '01011111111');
        choose(el.querySelector<HTMLSelectElement>('#student-grade')!, 'الصف الأول الثانوي');
        return { harness, el };
      }

      it('warns before saving and saves when asked again', async () => {
        const { harness, el } = await fill();
        const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
        submit(el);
        const check = http.expectOne((r) => r.url === '/api/students/similar');
        expect(check.request.params.get('fullName')).toBe('احمد علي');
        expect(check.request.params.get('phone')).toBe('01011111111');
        check.flush([twin, { ...twin, id: 5, isActive: true, samePhone: false, phone: null }]);
        await harness.fixture.whenStable();
        http.expectNone((r) => r.method === 'POST');

        const warning = el.querySelector('.similar')!;
        const items = Array.from(warning.querySelectorAll('li'));
        expect(items.length).toBe(2);
        expect(items[0].querySelector('a')!.getAttribute('href')).toBe('/students/4');
        expect(items[0].querySelector('.badge')!.textContent).toBe('مؤرشف');
        expect(items[0].querySelector('.reason')!.textContent).toBe('نفس الاسم ورقم الهاتف');
        expect(items[1].querySelector('.reason')!.textContent).toBe('نفس الاسم');
        expect(items[1].querySelector('.badge')).toBeNull();

        submit(el);
        http.expectNone((r) => r.url === '/api/students/similar');
        http.expectOne((r) => r.method === 'POST').flush({ ...student, id: 13 });
        expect(navigate).toHaveBeenCalledWith(['/students', 13]);
      });

      it('checks again after the name or phone changes', async () => {
        const { harness, el } = await fill();
        submit(el);
        http
          .expectOne((r) => r.url === '/api/students/similar')
          .flush([{ ...twin, sameName: false }]);
        await harness.fixture.whenStable();
        expect(el.querySelector('.similar .reason')!.textContent).toBe('نفس رقم الهاتف');

        type(el.querySelector<HTMLInputElement>('#student-phone')!, '01033333333');
        submit(el);
        http.expectOne((r) => r.url === '/api/students/similar').flush([]);
        await harness.fixture.whenStable();
        expect(el.querySelector('.similar')).toBeNull();
        http.expectOne((r) => r.method === 'POST').flush({ ...student, id: 14 });
      });

      it('saves anyway when the check fails', async () => {
        const { el } = await fill();
        submit(el);
        http
          .expectOne((r) => r.url === '/api/students/similar')
          .flush(null, { status: 500, statusText: 'Server Error' });
        http.expectOne((r) => r.method === 'POST').flush({ ...student, id: 15 });
      });
    });

    it('edits a student and keeps their archived grade selectable', async () => {
      const harness = await RouterTestingHarness.create('/students/7/edit');
      http.expectOne('/api/grades?includeArchived=true').flush(grades);
      http.expectOne('/api/students/7').flush(student);
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

      const options = Array.from(el.querySelectorAll('#student-grade option')).map((o) =>
        o.textContent!.trim(),
      );
      expect(options).toEqual(['اختر الصف', 'الصف الأول الثانوي', 'الصف القديم (مؤرشف)']);
      expect(el.querySelector<HTMLInputElement>('#student-joined')!.value).toBe('01/09/2026');

      submit(el);
      const update = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/students/7');
      expect(update.request.body).toMatchObject({
        gradeId: 11,
        guardianRelation: 'الأب',
        joinedOn: '2026-09-01',
      });
      update.flush(student);
    });
  });

  describe('detail', () => {
    const examResults: StudentExamItem[] = [
      {
        examId: 41,
        groupId: 5,
        groupName: 'رياضيات أولى',
        title: 'الباب الثاني',
        heldOn: '2026-12-10',
        maxScore: 20,
        score: null,
        isAbsent: true,
      },
      {
        examId: 40,
        groupId: 5,
        groupName: 'رياضيات أولى',
        title: 'الباب الأول',
        heldOn: '2026-12-01',
        maxScore: 20,
        score: 18.5,
        isAbsent: false,
      },
    ];

    /** The report links that still open are asked for on a manager's screen only. */
    function flushLinks(role: 'Manager' | 'Employee') {
      const asked = http.match('/api/students/7/report-links');
      expect(asked).toHaveLength(role === 'Manager' ? 1 : 0);
      asked[0]?.flush([
        {
          id: 3,
          month: '2026-11-01',
          createdByName: 'المدير',
          createdAtUtc: '2026-12-01T10:00:00Z',
          expiresAtUtc: '2026-12-31T10:00:00Z',
        },
      ]);
    }

    it('shows managers the report links that still open', async () => {
      const { el } = await openDetail('Manager');
      expect(el.querySelector('app-report-links tbody')!.textContent).toContain('نوفمبر 2026');
    });

    it('asks for no report links when the plan does not have them', async () => {
      useCentre(allFeatures.filter((f) => f !== Feature.reportLink));
      await signInAs('Manager');
      const harness = await RouterTestingHarness.create('/students/7');
      http.expectOne('/api/students/7').flush(student);
      http.match(() => true);
      await harness.fixture.whenStable();
      expect(harness.routeNativeElement!.querySelector('app-report-links')).toBeNull();
      http.expectNone('/api/students/7/report-links');
    });

    it('just says the group is full when the plan has no waiting lists', async () => {
      useCentre(allFeatures.filter((f) => f !== Feature.waitingList));
      const { harness, el } = await openDetail('Employee');
      choose(el.querySelector<HTMLSelectElement>('#enroll-group')!, 'فيزياء أولى · منى حسن');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      http
        .expectOne('/api/groups/6/enrollments')
        .flush({ errors: { groupId: ['group_full'] } }, { status: 409, statusText: 'Conflict' });
      await harness.fixture.whenStable();
      expect(el.textContent).toContain('المجموعة مكتملة، ولا يوجد فيها مكان حاليًا.');
      expect(el.querySelector('app-join-waiting')).toBeNull();
    });

    async function openDetail(role: 'Manager' | 'Employee', value: Student = student) {
      await signInAs(role);
      const harness = await RouterTestingHarness.create('/students/7');
      http.expectOne('/api/students/7').flush(value);
      http.expectOne('/api/groups').flush(groups);
      http.expectOne('/api/students/7/attendance').flush(attendance);
      http.expectOne('/api/students/7/exams').flush(examResults);
      http.expectOne('/api/students/7/balance').flush(balance);
      await harness.fixture.whenStable();
      flushLinks(role);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    it('shows the student’s exam results, absences included', async () => {
      const { el } = await openDetail('Employee');
      const section = el.querySelector('section[aria-labelledby="exams-title"]')!;
      const rows = Array.from(section.querySelectorAll('tbody tr')).map((r) =>
        Array.from(r.querySelectorAll('td')).map((td) => td.textContent!.trim()),
      );
      expect(rows).toEqual([
        ['10/12/2026', 'الباب الثاني', 'رياضيات أولى', 'غائب'],
        ['01/12/2026', 'الباب الأول', 'رياضيات أولى', '18.5 من 20'],
      ]);
      expect(section.querySelector('tbody a')!.getAttribute('href')).toBe('/exams/41');
    });

    it('shows details and groups with dates as day/month/year', async () => {
      const { el } = await openDetail('Employee');
      expect(el.querySelector('dl')!.textContent).toContain('01/09/2026');
      expect(el.querySelector('dl')!.textContent).toContain('محمود (الأب)');
      const rows = Array.from(
        el.querySelectorAll('section[aria-labelledby="groups-title"] tbody tr'),
      ).map((r) =>
        Array.from(r.querySelectorAll('td'))
          .slice(0, 3)
          .map((td) => td.textContent!.trim()),
      );
      expect(rows).toEqual([
        ['رياضيات أولى', '15/09/2026', '—'],
        ['فيزياء أولى', '15/09/2026', '30/11/2026'],
      ]);
    });

    it('shows the student’s attendance with totals', async () => {
      const { el } = await openDetail('Employee');
      const section = el.querySelector('section[aria-labelledby="attendance-title"]')!;
      expect(
        section
          .querySelector('.counts')!
          .textContent!.replace(/[^\S\u00a0]+/g, ' ')
          .trim(),
      ).toBe('حاضر 1 · غائب 1 · بعذر 0');
      const rows = Array.from(section.querySelectorAll('tbody tr')).map((r) =>
        Array.from(r.querySelectorAll('td')).map((td) => td.textContent!.trim()),
      );
      expect(rows).toEqual([
        ['10/12/2026', 'رياضيات أولى', 'غائب'],
        ['03/12/2026', 'رياضيات أولى', 'حاضر'],
      ]);
      expect(section.querySelector('tbody a')!.getAttribute('href')).toBe(
        '/groups/5/attendance/2026-12-10',
      );
    });

    it('shows the account: what is due, unpaid months oldest first, and recent receipts', async () => {
      const { el } = await openDetail('Employee');
      const section = el.querySelector('section[aria-labelledby="account-title"]')!;
      expect(section.querySelector('dl')!.textContent).toContain('200\u00a0ج.م');
      expect(section.querySelector('dl')!.textContent).toContain('300\u00a0ج.م');
      const unpaid = Array.from(section.querySelectorAll('table.unpaid tbody tr')).map((r) =>
        Array.from(r.querySelectorAll('td')).map((td) => td.textContent!.trim()),
      );
      expect(unpaid).toEqual([
        ['ديسمبر 2026', 'رياضيات أولى', '300\u00a0ج.م', '200\u00a0ج.م'],
        ['يناير 2027', 'رياضيات أولى', '300\u00a0ج.م', '300\u00a0ج.م'],
      ]);
      expect(section.querySelector('table.payments tbody td')!.textContent).toContain('ملغي');
      expect(
        Array.from(section.querySelectorAll('.page-header a')).map((a) => [
          a.textContent!.trim(),
          a.getAttribute('href'),
        ]),
      ).toEqual([
        ['كشف حساب للطباعة', '/students/7/statement'],
        ['تسجيل دفعة', '/payments/new?studentId=7'],
      ]);
    });

    it('lists no siblings when none share the guardian phone', async () => {
      const { el } = await openDetail('Employee');
      expect(el.querySelector('table.siblings')).toBeNull();
    });

    it('lists siblings with what each owes and the family total, and opens one', async () => {
      const family: StudentBalance = {
        ...balance,
        siblings: [
          { studentId: 8, fullName: 'علي محمود', isActive: true, duePiasters: 15000 },
          { studentId: 9, fullName: 'منى محمود', isActive: false, duePiasters: 0 },
        ],
        familyDuePiasters: 35000,
      };
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/students/7');
      http.expectOne('/api/students/7').flush(student);
      http.expectOne('/api/groups').flush(groups);
      http.expectOne('/api/students/7/attendance').flush(attendance);
      http.expectOne('/api/students/7/exams').flush(examResults);
      http.expectOne('/api/students/7/balance').flush(family);
      await harness.fixture.whenStable();
      const el = harness.routeNativeElement!;
      const text = (e: Element) => e.textContent!.replace(/[^\S\u00a0]+/g, ' ').trim();
      const table = el.querySelector('table.siblings')!;
      expect(
        Array.from(table.querySelectorAll('tbody tr')).map((r) =>
          Array.from(r.querySelectorAll('td')).map(text),
        ),
      ).toEqual([
        ['علي محمود', '150\u00a0ج.م'],
        ['منى محمودمؤرشف', '0\u00a0ج.م'],
      ]);
      expect(table.querySelector('tr[data-student="9"] .badge')!.textContent).toBe('مؤرشف');
      expect(table.querySelector('tr[data-student="8"] .badge')).toBeNull();
      expect(table.querySelector('tr[data-student="9"]')!.classList).toContain('archived');
      expect(Array.from(table.querySelectorAll('tfoot th, tfoot td')).map(text)).toEqual([
        'المستحق على الأسرة كلها',
        '350\u00a0ج.م',
      ]);
      expect(el.querySelector('.more-siblings')).toBeNull();

      // The same page shows the sibling: everything is asked for again and the old student is gone.
      table.querySelector<HTMLAnchorElement>('tr[data-student="8"] a')!.click();
      await harness.fixture.whenStable();
      const sibling = http.expectOne('/api/students/8');
      http.expectOne('/api/students/8/attendance').flush([]);
      http.expectOne('/api/students/8/exams').flush([]);
      const siblingBalance = http.expectOne('/api/students/8/balance');
      http.expectNone('/api/groups');
      await harness.fixture.whenStable();
      expect(el.querySelector('table.siblings')).toBeNull();
      expect(el.textContent).not.toContain('سارة محمود');
      sibling.flush({ ...student, id: 8, fullName: 'علي محمود' });
      await harness.fixture.whenStable();
      // Student 7's account is not shown while student 8's is on its way.
      expect(el.querySelector('table.siblings')).toBeNull();
      expect(el.querySelector('section[aria-labelledby="account-title"] dl')).toBeNull();
      siblingBalance.flush({
        ...family,
        studentId: 8,
        siblings: [{ studentId: 7, fullName: 'سارة محمود', isActive: true, duePiasters: 20000 }],
        moreSiblings: true,
      });
      await harness.fixture.whenStable();
      expect(el.querySelector('h1')!.textContent).toContain('علي محمود');
      expect(el.querySelector('table.siblings tr[data-student="7"]')).not.toBeNull();
      expect(el.querySelector('.more-siblings')!.textContent).toContain('يظهر أول 1 فقط');
    });

    const discount: NonNullable<StudentBalance['siblingDiscount']> = {
      applies: true,
      excluded: false,
      rule: {
        kind: 'Percentage',
        percentBasisPoints: 1000,
        amountPiasters: null,
        allSiblings: false,
      },
      matched: [{ studentId: 8, fullName: 'علي محمود' }],
    };

    async function openWithDiscount(
      role: 'Manager' | 'Employee',
      siblingDiscount: StudentBalance['siblingDiscount'],
    ) {
      await signInAs(role);
      const harness = await RouterTestingHarness.create('/students/7');
      http.expectOne('/api/students/7').flush(student);
      http.expectOne('/api/groups').flush(groups);
      http.expectOne('/api/students/7/attendance').flush(attendance);
      http.expectOne('/api/students/7/exams').flush(examResults);
      http.expectOne('/api/students/7/balance').flush({ ...balance, siblingDiscount });
      await harness.fixture.whenStable();
      flushLinks(role);
      return { harness, el: harness.routeNativeElement! };
    }

    it('says which siblings give the student a discount, and lets a manager take them out', async () => {
      const { harness, el } = await openWithDiscount('Manager', discount);
      const notice = () => el.querySelector('.sibling-discount')!;
      expect(notice().textContent).toContain('10% من الاشتراك');
      expect(notice().querySelector('a')!.getAttribute('href')).toBe('/students/8');

      notice().querySelector('button')!.click();
      const request = http.expectOne('/api/students/7/sibling-discount');
      expect(request.request.method).toBe('PUT');
      expect(request.request.body).toEqual({ excluded: true });
      request.flush({ excluded: true });
      http.expectOne('/api/students/7/balance').flush({
        ...balance,
        siblingDiscount: { ...discount, applies: false, excluded: true, matched: [] },
      });
      await harness.fixture.whenStable();
      expect(notice().textContent).toContain('مستثنى من خصم الإخوة');

      notice().querySelector('button')!.click();
      const back = http.expectOne('/api/students/7/sibling-discount');
      expect(back.request.body).toEqual({ excluded: false });
      back.flush({ excluded: false });
      http
        .expectOne('/api/students/7/balance')
        .flush({ ...balance, siblingDiscount: { ...discount, applies: false } });
      await harness.fixture.whenStable();
      expect(notice().textContent).toContain('الأول بين إخوته');
    });

    it('shows employees the siblings discount without the switch, and nothing without siblings', async () => {
      const { el } = await openWithDiscount('Employee', discount);
      expect(el.querySelector('.sibling-discount')).not.toBeNull();
      expect(el.querySelector('.sibling-discount button')).toBeNull();
    });

    it('has no siblings discount notice when no sibling counts', async () => {
      const { el } = await openWithDiscount('Manager', {
        ...discount,
        applies: false,
        matched: [],
      });
      expect(el.querySelector('.sibling-discount')).toBeNull();
    });

    it('drops a late answer for the student shown before', async () => {
      const { harness, el } = await openDetail('Employee');
      await harness.navigateByUrl('/students/8');
      const late = http.expectOne('/api/students/8');
      const lateAttendance = http.expectOne('/api/students/8/attendance');
      const lateExams = http.expectOne('/api/students/8/exams');
      const lateBalance = http.expectOne('/api/students/8/balance');
      await harness.navigateByUrl('/students/9');
      http.expectOne('/api/students/9').flush({ ...student, id: 9, fullName: 'الحالي' });
      http.expectOne('/api/students/9/attendance').flush([]);
      http.expectOne('/api/students/9/exams').flush([]);
      http.expectOne('/api/students/9/balance').flush(balance);
      // Student 8's answers arrive after student 9's.
      late.flush({ ...student, id: 8, fullName: 'متأخر' });
      lateAttendance.flush(attendance);
      lateExams.flush(examResults);
      lateBalance.flush({
        ...balance,
        siblings: [{ studentId: 7, fullName: 'سارة محمود', isActive: true, duePiasters: 1 }],
      });
      await harness.fixture.whenStable();
      expect(el.querySelector('h1')!.textContent).toContain('الحالي');
      expect(el.querySelector('table.siblings')).toBeNull();
      expect(el.textContent).not.toContain('الباب الثاني');
      expect(
        el.querySelectorAll('section[aria-labelledby="attendance-title"] tbody tr td a').length,
      ).toBe(0);
    });

    it('hides the account, attendance and exams, and asks for none, when their features are off', async () => {
      useCentre([]);
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create('/students/7');
      http.expectOne('/api/students/7').flush(student);
      http.expectOne('/api/groups').flush(groups);
      await harness.fixture.whenStable();
      http.expectNone('/api/students/7/attendance');
      http.expectNone('/api/students/7/balance');
      http.expectNone('/api/students/7/exams');
      const el = harness.routeNativeElement!;
      expect(el.querySelector('section[aria-labelledby="exams-title"]')).toBeNull();
      expect(el.querySelector('section[aria-labelledby="account-title"]')).toBeNull();
      expect(el.querySelector('section[aria-labelledby="attendance-title"]')).toBeNull();
      expect(el.querySelector('section[aria-labelledby="groups-title"]')).not.toBeNull();
    });

    it('lets employees edit but not archive', async () => {
      const { el } = await openDetail('Employee');
      const actions = Array.from(
        el.querySelector('.page-header')!.querySelectorAll('.actions > *'),
      ).map((a) => a.textContent!.trim());
      expect(actions).toEqual(['تعديل', 'التقرير الشهري']);
      expect(el.querySelector('.page-header a[href="/students/7/report"]')).not.toBeNull();
    });

    it('offers only groups the student is not in, and enrolls with an optional date', async () => {
      const { harness, el } = await openDetail('Employee');
      const select = el.querySelector<HTMLSelectElement>('#enroll-group')!;
      expect(Array.from(select.options).map((o) => o.textContent!.trim())).toEqual([
        'اختر المجموعة',
        'فيزياء أولى · منى حسن',
      ]);

      choose(select, 'فيزياء أولى · منى حسن');
      type(el.querySelector<HTMLInputElement>('#enroll-date')!, '2026-12-01');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));

      const enroll = http.expectOne('/api/groups/6/enrollments');
      expect(enroll.request.body).toEqual({ studentId: 7, enrolledOn: '2026-12-01' });
      enroll.flush({});
      http.expectOne('/api/students/7').flush(student);
    });

    it('starts the enrolment date at today, and goes back to today after enrolling', async () => {
      const today = TestBed.inject(Clock).today();
      const { harness, el } = await openDetail('Employee');
      const date = () => el.querySelector<HTMLInputElement>('#enroll-date')!;
      expect(date().value).toBe(formatDate(today));

      choose(el.querySelector<HTMLSelectElement>('#enroll-group')!, 'فيزياء أولى · منى حسن');
      type(date(), '2026-12-01');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      http.expectOne('/api/groups/6/enrollments').flush({});
      http.expectOne('/api/students/7').flush(student);
      await harness.fixture.whenStable();
      expect(date().value).toBe(formatDate(today));

      // Left untouched, today is what is sent.
      choose(el.querySelector<HTMLSelectElement>('#enroll-group')!, 'فيزياء أولى · منى حسن');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      expect(http.expectOne('/api/groups/6/enrollments').request.body).toEqual({
        studentId: 7,
        enrolledOn: today,
      });
    });

    it('shows why enrolling failed', async () => {
      const { harness, el } = await openDetail('Employee');
      choose(el.querySelector<HTMLSelectElement>('#enroll-group')!, 'فيزياء أولى · منى حسن');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      http
        .expectOne('/api/groups/6/enrollments')
        .flush(
          { errors: { studentId: ['already_enrolled'] } },
          { status: 409, statusText: 'Conflict' },
        );
      await harness.fixture.whenStable();
      expect(el.querySelector('.status.error')!.textContent).toContain('مسجل بالفعل');
    });

    it('offers the waiting list of a full group', async () => {
      const { harness, el } = await openDetail('Employee');
      choose(el.querySelector<HTMLSelectElement>('#enroll-group')!, 'فيزياء أولى · منى حسن');
      await harness.fixture.whenStable();
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      http
        .expectOne('/api/groups/6/enrollments')
        .flush({ errors: { groupId: ['group_full'] } }, { status: 409, statusText: 'Conflict' });
      await harness.fixture.whenStable();

      const dialog = el.querySelector('app-join-waiting dialog')!;
      expect(dialog.textContent).toContain('فيزياء أولى');
      dialog.querySelector('form')!.dispatchEvent(new Event('submit'));
      const added = http.expectOne('/api/groups/6/waiting');
      expect(added.request.body).toEqual({ studentId: 7, note: null });
      added.flush({});
      await harness.fixture.whenStable();
      expect(el.querySelector('section[aria-labelledby="groups-title"] .status')!.textContent).toBe(
        'أُضيف إلى قائمة انتظار فيزياء أولى.',
      );
    });

    it('ends an enrollment after confirming in place', async () => {
      const { harness, el } = await openDetail('Employee');
      const row = el.querySelector('tbody tr')!;
      row.querySelector<HTMLButtonElement>('app-end-enrollment button')!.click();
      await harness.fixture.whenStable();
      http.expectNone((r) => r.url.endsWith('/end'));

      type(row.querySelector<HTMLInputElement>('.date-input input[type=text]')!, '10/12/2026');
      row.querySelector<HTMLButtonElement>('button.danger')!.click();
      const end = http.expectOne('/api/groups/5/enrollments/1/end');
      expect(end.request.body).toEqual({ leftOn: '2026-12-10' });
      end.flush({});
      http.expectOne('/api/students/7').flush(student);
    });

    it('warns managers that archiving ends current groups', async () => {
      const { harness, el } = await openDetail('Manager');
      const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      Array.from(el.querySelectorAll('button'))
        .find((b) => b.textContent!.trim() === 'أرشفة')!
        .click();
      await harness.fixture.whenStable();

      expect(ask.mock.calls[0][0]).toContain('سيتم إنهاء تسجيله في مجموعة واحدة');
      http.expectOne('/api/students/7/archive').flush({ ...student, isActive: false });
      await harness.fixture.whenStable();
      expect(el.querySelector('h1 .badge')!.textContent).toBe('مؤرشف');
      expect(el.querySelector('#enroll-group')).toBeNull();
    });
  });
});
