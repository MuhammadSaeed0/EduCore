import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Route, UrlSegment, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { firstValueFrom, isObservable } from 'rxjs';
import { AttendanceApi } from '../../core/api/attendance.api';
import { ExamsApi } from '../../core/api/exams.api';
import { GroupsApi } from '../../core/api/groups.api';
import { SessionChange, SessionSheet } from '../../core/api/models';
import { TeacherGroup, TeacherPayroll, TeacherStudentRow } from '../../core/api/teaching.api';
import { teacherMatch } from '../../core/auth.guard';
import { Feature } from '../../core/features';
import { ShellComponent } from '../../layout/shell';
import { Clock } from '../../shared/clock';
import { allFeatures, useCentre } from '../../testing/centre';
import { answerSessionChanges, pickMonth, signInAs } from '../../testing/test-helpers';
import { AttendancePage } from '../attendance/attendance.page';
import { ExamSheetPage } from '../exams/exam-sheet.page';
import { ExamsPage } from '../exams/exams.page';
import { MyDayPage } from './my-day.page';
import { MyGroupPage } from './my-group.page';
import { MyGroupsPage } from './my-groups.page';
import { MyPayPage } from './my-pay.page';
import { MyStudentPage } from './my-student.page';

@Component({ template: 'stub' })
class Stub {}

// 2026-12-13 is a Sunday (day 0).
const today = '2026-12-13';

const group = (id: number, name: string, extra: Partial<TeacherGroup> = {}): TeacherGroup => ({
  id,
  name,
  subjectId: 1,
  subjectName: 'رياضيات',
  gradeId: 10,
  gradeName: 'الصف الأول الثانوي',
  teacherId: 20,
  teacherName: 'أحمد علي',
  isActive: true,
  activeStudents: 2,
  schedules: [],
  ...extra,
});

const physics = group(5, 'رياضيات أولى', {
  schedules: [{ day: 0, startTime: '16:00:00', endTime: '18:00:00' }],
});
const evening = group(6, 'رياضيات مساء', {
  schedules: [{ day: 0, startTime: '19:00:00', endTime: '20:00:00' }],
});
const tuesday = group(7, 'رياضيات الثلاثاء', {
  schedules: [{ day: 2, startTime: '16:00:00', endTime: '18:00:00' }],
});
const archived = group(8, 'مجموعة قديمة', { isActive: false, activeStudents: 0 });

const roster = (phones: boolean): TeacherStudentRow[] => [
  {
    studentId: 7,
    fullName: 'سارة محمود',
    phone: phones ? '01200000001' : null,
    isMember: true,
    present: 3,
    absent: 1,
    excused: 0,
  },
  {
    studentId: 9,
    fullName: 'ليلى حسن',
    phone: null,
    isMember: false,
    present: 1,
    absent: 0,
    excused: 1,
  },
];

describe('teacher account screens', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'groups', component: MyGroupsPage },
          { path: 'groups/:id', component: MyGroupPage },
          { path: 'groups/:id/students/:studentId', component: MyStudentPage },
          { path: 'groups/:id/attendance/:date', component: AttendancePage },
          { path: 'attendance', component: MyDayPage },
          { path: 'exams', component: ExamsPage },
          { path: 'exams/:id', component: ExamSheetPage },
          { path: 'my-pay', component: MyPayPage },
          { path: 'shell', component: ShellComponent },
          { path: '**', component: Stub },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => today } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    useCentre();
  });

  afterEach(() => http.verify());

  async function open(url: string) {
    const harness = await RouterTestingHarness.create(url);
    return { harness, el: harness.routeNativeElement! };
  }

  async function settle(harness: RouterTestingHarness) {
    await harness.fixture.whenStable();
    harness.detectChanges();
  }

  const texts = (el: Element, selector: string) =>
    Array.from(el.querySelectorAll(selector)).map((e) =>
      e.textContent!.replace(/\s+/g, ' ').trim(),
    );

  describe('menu', () => {
    async function menu(features: string[] = allFeatures): Promise<string[]> {
      useCentre(features);
      await signInAs('Teacher');
      const { harness } = await open('/shell');
      harness.detectChanges();
      return texts(harness.routeNativeElement!, 'nav a');
    }

    it('shows a teacher only their own pages', async () => {
      expect(await menu()).toEqual(['مجموعاتي', 'الجدول', 'الحضور', 'الامتحانات', 'مستحقاتي']);
    });

    it('follows the centre’s features', async () => {
      const without = (...off: string[]) => allFeatures.filter((f) => !off.includes(f));
      expect(await menu(without(Feature.exams))).toEqual([
        'مجموعاتي',
        'الجدول',
        'الحضور',
        'مستحقاتي',
      ]);
    });

    it('hides attendance and pay when those features are off', async () => {
      const items = await menu(
        allFeatures.filter((f) => f !== Feature.attendance && f !== Feature.teacherPayroll),
      );
      expect(items).toEqual(['مجموعاتي', 'الجدول', 'الامتحانات']);
    });

    it('names the account a teacher’s', async () => {
      await signInAs('Teacher');
      const { harness } = await open('/shell');
      harness.detectChanges();
      expect(harness.routeNativeElement!.querySelector('.who small')!.textContent).toBe('مدرس');
    });
  });

  describe('routing and API', () => {
    const match = async () => {
      const result = TestBed.runInInjectionContext(() =>
        teacherMatch({} as Route, [] as UrlSegment[], {} as never),
      );
      return isObservable(result) ? firstValueFrom(result) : result;
    };

    it('matches the teacher routes for a teacher', async () => {
      await signInAs('Teacher');
      expect(await match()).toBe(true);
    });

    it('does not match the teacher routes for staff', async () => {
      await signInAs('Employee');
      expect(await match()).toBe(false);
    });

    it('sends a teacher’s groups, sheets and exams to the teacher API', async () => {
      await signInAs('Teacher');
      TestBed.inject(GroupsApi).list({ teacherId: 3 }).subscribe();
      TestBed.inject(GroupsApi).get(5).subscribe();
      TestBed.inject(AttendanceApi).sheet(5, today).subscribe();
      TestBed.inject(AttendanceApi).save(5, today, { notes: null, records: [] }).subscribe();
      TestBed.inject(ExamsApi).list(5).subscribe();
      TestBed.inject(ExamsApi).get(4).subscribe();
      TestBed.inject(ExamsApi).saveResults(4, []).subscribe();

      expect(http.expectOne('/api/teacher/groups').request.params.keys()).toEqual([]);
      http.expectOne('/api/teacher/groups/5');
      http.expectOne({ method: 'GET', url: `/api/teacher/groups/5/sessions/${today}` });
      http.expectOne({ method: 'PUT', url: `/api/teacher/groups/5/sessions/${today}` });
      http.expectOne((r) => r.url === '/api/teacher/exams' && r.params.get('groupId') === '5');
      http.expectOne({ method: 'GET', url: '/api/teacher/exams/4' });
      http.expectOne({ method: 'PUT', url: '/api/teacher/exams/4/results' });
    });

    it('keeps staff on the staff API', async () => {
      await signInAs('Employee');
      TestBed.inject(GroupsApi).get(5).subscribe();
      TestBed.inject(ExamsApi).get(4).subscribe();
      TestBed.inject(AttendanceApi).sheet(5, today).subscribe();
      http.expectOne('/api/groups/5');
      http.expectOne('/api/exams/4');
      http.expectOne(`/api/groups/5/sessions/${today}`);
    });
  });

  describe('my groups', () => {
    it('lists the teacher’s groups, active ones first', async () => {
      await signInAs('Teacher');
      const { harness, el } = await open('/groups');
      http.expectOne('/api/teacher/groups').flush([archived, physics, tuesday]);
      await settle(harness);
      expect(texts(el, '.teacher-groups h2 a')).toEqual([
        'رياضيات أولى',
        'رياضيات الثلاثاء',
        'مجموعة قديمة',
      ]);
      expect(el.querySelector('[data-group="8"] .badge')!.textContent).toBe('مؤرشفة');
      expect(el.querySelector('[data-group="5"]')!.textContent).toContain('طالبان');
      expect(el.querySelector('[data-group="5"] a')!.getAttribute('href')).toBe('/groups/5');
    });

    it('says so when the teacher has no groups', async () => {
      await signInAs('Teacher');
      const { harness, el } = await open('/groups');
      http.expectOne('/api/teacher/groups').flush([]);
      await settle(harness);
      expect(el.querySelector('.status')!.textContent).toContain('لا توجد مجموعات');
    });
  });

  describe('one group', () => {
    async function openGroup(phones: boolean, features = allFeatures) {
      useCentre(features);
      await signInAs('Teacher');
      const { harness, el } = await open('/groups/5');
      http.expectOne('/api/teacher/groups/5').flush(physics);
      http.expectOne('/api/teacher/groups/5/students').flush(roster(phones));
      if (features.includes(Feature.attendance)) {
        http
          .expectOne('/api/teacher/groups/5/sessions')
          .flush([{ id: 1, date: '2026-12-06', present: 2, absent: 0, excused: 0, notes: null }]);
      }
      await settle(harness);
      return el;
    }

    it('shows the students with their attendance, without phone numbers or fees', async () => {
      const el = await openGroup(false);
      expect(texts(el, '.roster thead th')).toEqual(['الطالب', 'حاضر', 'غائب', 'بعذر']);
      expect(texts(el, '[data-student="7"] td')).toEqual(['سارة محمود', '3', '1', '0']);
      expect(el.querySelector('[data-student="9"]')!.textContent).toContain('غادر المجموعة');
      expect(el.querySelector('[data-student="7"] a')!.getAttribute('href')).toBe(
        '/groups/5/students/7',
      );
      expect(el.textContent).not.toContain('الاشتراك');
      expect(el.textContent).not.toContain('ج.م');
    });

    it('shows phone numbers when the manager allows it', async () => {
      const el = await openGroup(true);
      expect(texts(el, '.roster thead th')).toContain('الموبايل');
      expect(el.querySelector('[data-student="7"]')!.textContent).toContain('01200000001');
    });

    it('takes today’s attendance and opens past sessions', async () => {
      const el = await openGroup(false);
      const links = Array.from(el.querySelectorAll('a')).map((a) => a.getAttribute('href'));
      expect(links).toContain(`/groups/5/attendance/${today}`);
      expect(links).toContain('/groups/5/attendance/2026-12-06');
      expect(links).toContain('/exams?group=5');
    });

    it('leaves attendance and exams out when those features are off', async () => {
      const el = await openGroup(
        false,
        allFeatures.filter((f) => f !== Feature.attendance && f !== Feature.exams),
      );
      expect(texts(el, '.roster thead th')).toEqual(['الطالب']);
      expect(el.querySelector('#sessions-title')).toBeNull();
      expect(texts(el, 'a.button')).toEqual([]);
    });
  });

  it('shows a student’s attendance and marks in the group', async () => {
    await signInAs('Teacher');
    const { harness, el } = await open('/groups/5/students/7');
    http.expectOne('/api/teacher/groups/5/students/7').flush({
      studentId: 7,
      fullName: 'سارة محمود',
      phone: null,
      groupId: 5,
      groupName: 'رياضيات أولى',
      attendance: [
        { sessionId: 1, groupId: 5, groupName: 'رياضيات أولى', date: '2026-12-06', status: 2 },
      ],
      exams: [
        {
          examId: 4,
          groupId: 5,
          groupName: 'رياضيات أولى',
          title: 'الباب الأول',
          heldOn: '2026-12-01',
          maxScore: 20,
          score: 18.5,
          isAbsent: false,
        },
      ],
    });
    await settle(harness);
    expect(el.querySelector('h1')!.textContent).toBe('سارة محمود');
    expect(el.textContent).not.toContain('الموبايل');
    expect(texts(el, '[aria-labelledby="attendance-title"] tbody td')[1]).toBe('غائب');
    expect(texts(el, '[aria-labelledby="exams-title"] tbody td')[2]).toBe('18.5 من 20');
  });

  it('lists today’s meetings first, then the other active groups', async () => {
    await signInAs('Teacher');
    const { harness, el } = await open('/attendance');
    http.expectOne('/api/teacher/groups').flush([evening, tuesday, physics, archived]);
    answerSessionChanges();
    await settle(harness);
    expect(texts(el, '[aria-labelledby="today-title"] li strong')).toEqual([
      'رياضيات أولى',
      'رياضيات مساء',
    ]);
    expect(texts(el, '[aria-labelledby="others-title"] li strong')).toEqual(['رياضيات الثلاثاء']);
    expect(el.querySelector('[data-group="5"] a')!.getAttribute('href')).toBe(
      `/groups/5/attendance/${today}`,
    );
  });

  it('shows a cancelled session today, and a make-up among today’s', async () => {
    await signInAs('Teacher');
    const { harness, el } = await open('/attendance');
    http.expectOne('/api/teacher/groups').flush([evening, tuesday, physics]);
    const change: SessionChange = {
      id: 1,
      groupId: 6,
      groupName: 'رياضيات مساء',
      date: today,
      kind: 1,
      reason: 'إجازة',
      startTime: null,
      endTime: null,
      replacesDate: null,
      createdByName: 'منى',
    };
    http.expectOne(`/api/teacher/session-changes?from=${today}&to=${today}`).flush([
      change,
      {
        ...change,
        id: 2,
        groupId: 7,
        kind: 2,
        reason: null,
        startTime: '12:00:00',
        endTime: '13:00:00',
      },
    ]);
    await settle(harness);
    expect(texts(el, '[aria-labelledby="today-title"] li strong')).toEqual([
      'رياضيات الثلاثاء',
      'رياضيات أولى',
      'رياضيات مساء',
    ]);
    const cancelled = el.querySelector('[data-group="6"]')!;
    expect(cancelled.textContent).toContain('ملغية');
    expect(cancelled.querySelector('a')).toBeNull();
    expect(el.querySelector('[data-group="7"]')!.textContent).toContain('تعويضية');
    expect(el.querySelector('[aria-labelledby="others-title"]')).toBeNull();
  });

  describe('attendance sheet', () => {
    const sheet: SessionSheet = {
      groupId: 5,
      groupName: 'رياضيات أولى',
      date: '2026-12-06',
      exists: true,
      notes: null,
      students: [{ studentId: 7, studentName: 'سارة محمود', studentPhone: null, status: 1 }],
    };

    it('lets the teacher record attendance for their group', async () => {
      await signInAs('Teacher');
      const { harness, el } = await open('/groups/5/attendance/2026-12-06');
      http.expectOne('/api/teacher/groups/5').flush(physics);
      http.expectOne('/api/teacher/groups/5/sessions/2026-12-06').flush(sheet);
      await settle(harness);

      expect(el.querySelector<HTMLInputElement>('input[type=radio]')!.disabled).toBe(false);
      expect(el.querySelector('.read-only-note')).toBeNull();
      expect(el.querySelector('tbody a')!.getAttribute('href')).toBe('/groups/5/students/7');

      Array.from(el.querySelectorAll('button'))
        .find((b) => b.textContent!.includes('حفظ الحضور'))!
        .click();
      await settle(harness);
      const save = http.expectOne('/api/teacher/groups/5/sessions/2026-12-06');
      expect(save.request.method).toBe('PUT');
      save.flush(sheet);
      await settle(harness);
      expect(el.querySelector('.status.success')!.textContent).toContain('تم حفظ الحضور');
    });
  });

  describe('exams', () => {
    const summary = {
      id: 4,
      groupId: 5,
      groupName: 'رياضيات أولى',
      title: 'الباب الأول',
      heldOn: '2026-12-01',
      maxScore: 20,
      sat: 1,
      absent: 0,
      average: 18,
    };

    it('lets the teacher add an exam for one of their groups, opened on that group', async () => {
      await signInAs('Teacher');
      const { harness, el } = await open('/exams?group=5');
      http.expectOne('/api/teacher/groups').flush([physics, tuesday]);
      const list = http.expectOne((r) => r.url === '/api/teacher/exams');
      expect(list.request.params.get('groupId')).toBe('5');
      list.flush({ items: [summary], total: 1, page: 1, pageSize: 200 });
      await settle(harness);

      expect(el.querySelector('#new-exam-title')).not.toBeNull();
      expect(el.querySelector<HTMLSelectElement>('#exam-group')!.value).toBe('5');
      expect(el.querySelector<HTMLSelectElement>('#exams-filter')!.value).toBe('5');
      expect(el.querySelector('[data-exam="4"] a')!.getAttribute('href')).toBe('/exams/4');

      const title = el.querySelector<HTMLInputElement>('#exam-title')!;
      title.value = 'الباب الثاني';
      title.dispatchEvent(new Event('input'));
      el.querySelector<HTMLButtonElement>('form button[type=submit]')!.click();
      await settle(harness);
      const create = http.expectOne({ method: 'POST', url: '/api/teacher/exams' });
      expect(create.request.body).toEqual({
        groupId: 5,
        title: 'الباب الثاني',
        heldOn: today,
        maxScore: 20,
      });
      create.flush({ ...summary, id: 9, students: [] });
      await settle(harness);
      // On to the new exam's marks, through the teacher's API.
      http.expectOne('/api/teacher/exams/9').flush({ ...summary, id: 9, students: [] });
      await settle(harness);
    });

    it('lets the teacher enter marks, linking students to their history in the group', async () => {
      await signInAs('Teacher');
      const { harness, el } = await open('/exams/4');
      http.expectOne('/api/teacher/exams/4').flush({
        id: 4,
        groupId: 5,
        groupName: 'رياضيات أولى',
        title: 'الباب الأول',
        heldOn: '2026-12-01',
        maxScore: 20,
        students: [{ studentId: 7, studentName: 'سارة محمود', score: null, isAbsent: false }],
      });
      await settle(harness);
      expect(el.querySelector<HTMLInputElement>('tbody input')!.disabled).toBe(false);
      expect(el.querySelector('tbody a')!.getAttribute('href')).toBe('/groups/5/students/7');
      expect(texts(el, 'button')).not.toContain('حذف الامتحان');
    });
  });

  describe('my pay', () => {
    const pay = (month: string): TeacherPayroll => ({
      month: `${month}-01`,
      lines: [
        {
          groupId: 5,
          groupName: 'رياضيات أولى',
          rule: { kind: 2, percentBasisPoints: null, amountPiasters: 2500 },
          charges: 0,
          collectedPiasters: 0,
          sessions: 2,
          duePiasters: 5000,
        },
      ],
      duePiasters: 5000,
      paidPiasters: 2000,
      remainingPiasters: 3000,
      payouts: [{ number: 3, paidOn: `${month}-10`, amountPiasters: 2000 }],
    });

    it('shows the teacher’s own lines and payouts for the month, read-only', async () => {
      await signInAs('Teacher');
      const { harness, el } = await open('/my-pay');
      http.expectOne('/api/teacher/payroll?month=2026-12').flush(pay('2026-12'));
      await settle(harness);

      expect(el.querySelector('#pay-title')!.textContent).toBe('ديسمبر 2026');
      expect(texts(el, '.totals dd')).toEqual(['50 ج.م', '20 ج.م', '30 ج.م']);
      expect(texts(el, '.pay-lines tbody td')).toEqual([
        'رياضيات أولى',
        'حصتان × 25 ج.م',
        '50 ج.م',
      ]);
      expect(texts(el, '.payouts tbody td')[0]).toBe('3');
      expect(el.querySelectorAll('button')).toHaveLength(0);

      pickMonth(el.querySelector('app-month-picker')!, '2026-11');
      await settle(harness);
      http.expectOne('/api/teacher/payroll?month=2026-11').flush(pay('2026-11'));
      await settle(harness);
      expect(el.querySelector('#pay-title')!.textContent).toBe('نوفمبر 2026');
    });
  });
});
