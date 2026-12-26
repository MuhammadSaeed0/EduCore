import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Group, SessionChange, SessionSheet } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { unsavedChangesGuard } from '../../shared/unsaved-changes';
import { signInAs, type } from '../../testing/test-helpers';
import { AttendancePage } from './attendance.page';

@Component({ template: 'group page' })
class GroupStub {}

const group: Group = {
  id: 5,
  name: 'رياضيات أولى',
  subjectId: 1,
  subjectName: 'رياضيات',
  gradeId: 10,
  gradeName: 'الصف الأول الثانوي',
  teacherId: 20,
  teacherName: 'أحمد علي',
  monthlyFeePiasters: 30000,
  isActive: true,
  activeStudents: 3,
  schedules: [],
};

const sheet = (date: string, exists = false): SessionSheet => ({
  groupId: 5,
  groupName: 'رياضيات أولى',
  date,
  exists,
  notes: exists ? 'الفصل الثالث' : null,
  students: [
    { studentId: 7, studentName: 'سارة محمود', studentPhone: null, status: exists ? 1 : null },
    { studentId: 8, studentName: 'عمر خالد', studentPhone: null, status: exists ? 2 : null },
    { studentId: 9, studentName: 'ليلى حسن', studentPhone: null, status: exists ? 3 : null },
  ],
});

describe('attendance page', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'groups/:id', component: GroupStub },
          {
            path: 'groups/:id/attendance/:date',
            component: AttendancePage,
            canDeactivate: [unsavedChangesGuard],
          },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(
    date: string,
    value: SessionSheet | null,
    groupValue: Group = group,
    role: 'Employee' | 'Manager' = 'Employee',
  ) {
    await signInAs(role);
    const harness = await RouterTestingHarness.create(`/groups/5/attendance/${date}`);
    http.expectOne('/api/groups/5').flush(groupValue);
    if (value) {
      http.expectOne(`/api/groups/5/sessions/${date}`).flush(value);
    }
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  /** Saving today's sheet first reads it again, to keep cards scanned at the door meanwhile. */
  async function reread(harness: RouterTestingHarness, value: SessionSheet) {
    http.expectOne({ method: 'GET', url: `/api/groups/5/sessions/${value.date}` }).flush(value);
    // The confirmation and the save follow in later turns of the event loop.
    await new Promise((resolve) => setTimeout(resolve));
    await harness.fixture.whenStable();
  }

  const button = (el: HTMLElement, text: string) =>
    Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent!.trim() === text || b.getAttribute('aria-label') === text,
    )!;
  const choice = (el: HTMLElement, name: string, label: string) =>
    Array.from(el.querySelectorAll('tbody tr'))
      .find((r) => r.querySelector('td')!.textContent!.trim() === name)!
      .querySelectorAll<HTMLInputElement>('input[type=radio]')[
      ['حاضر', 'غائب', 'بعذر'].indexOf(label)
    ];
  const bar = (el: HTMLElement) =>
    el.querySelector<HTMLElement>('section[aria-label="ملخص الحضور وحفظه"]')!;
  const counts = (el: HTMLElement) =>
    bar(el).querySelector('.counts')!.textContent!.replace(/\s+/g, ' ').trim();

  it('shows a recorded sheet with its statuses and notes', async () => {
    const { el } = await open('2026-12-10', sheet('2026-12-10', true));
    expect(el.querySelector('h1')!.textContent).toContain('رياضيات أولى');
    expect(el.querySelector('#sheet-title .badge')!.textContent).toBe('مسجلة');
    expect(choice(el, 'سارة محمود', 'حاضر').checked).toBe(true);
    expect(choice(el, 'عمر خالد', 'غائب').checked).toBe(true);
    expect(choice(el, 'ليلى حسن', 'بعذر').checked).toBe(true);
    expect(el.querySelector<HTMLTextAreaElement>('#session-notes')!.value).toBe('الفصل الثالث');
    expect(counts(el)).toBe('حاضر 1 · غائب 1 · بعذر 1 · بدون تسجيل 0');
  });

  it('marks the rest present and saves every student’s status', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask');
    expect(el.querySelector('#sheet-title .badge')!.textContent).toBe('حصة جديدة');
    expect(counts(el)).toBe('حاضر 0 · غائب 0 · بعذر 0 · بدون تسجيل 3');

    choice(el, 'عمر خالد', 'غائب').click();
    button(el, 'الكل حاضر').click();
    type(el.querySelector('#session-notes')!, '  الفصل الرابع ');
    await harness.fixture.whenStable();
    expect(counts(el)).toBe('حاضر 2 · غائب 1 · بعذر 0 · بدون تسجيل 0');

    button(el, 'حفظ الحضور').click();
    await harness.fixture.whenStable();
    await reread(harness, sheet('2026-12-13'));
    const request = http.expectOne('/api/groups/5/sessions/2026-12-13');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({
      notes: 'الفصل الرابع',
      records: [
        { studentId: 7, status: 1 },
        { studentId: 8, status: 2 },
        { studentId: 9, status: 1 },
      ],
    });
    expect(ask).not.toHaveBeenCalled();
    request.flush(sheet('2026-12-13', true));
    await harness.fixture.whenStable();
    expect(el.querySelector('.status.success')!.textContent).toBe('تم حفظ الحضور.');
    expect(el.querySelector('#sheet-title .badge')!.textContent).toBe('مسجلة');
  });

  it('asks before saving a sheet with students left out, and sends only those marked', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    choice(el, 'سارة محمود', 'حاضر').click();

    button(el, 'حفظ الحضور').click();
    await harness.fixture.whenStable();
    await reread(harness, sheet('2026-12-13'));
    expect(ask).toHaveBeenCalledWith(expect.stringContaining('2 من الطلاب بدون تسجيل'), 'حفظ');
    http.expectNone('/api/groups/5/sessions/2026-12-13');

    ask.mockResolvedValue(true);
    button(el, 'حفظ الحضور').click();
    await harness.fixture.whenStable();
    await reread(harness, sheet('2026-12-13'));
    const request = http.expectOne('/api/groups/5/sessions/2026-12-13');
    expect(request.request.body.records).toEqual([{ studentId: 7, status: 1 }]);
    request.flush(sheet('2026-12-13', true));
  });

  it('keeps students scanned at the door while the sheet was open', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    choice(el, 'عمر خالد', 'غائب').click();

    button(el, 'حفظ الحضور').click();
    await harness.fixture.whenStable();
    // Meanwhile سارة's card was scanned, and عمر's too; the absence marked here stays.
    const scanned = sheet('2026-12-13');
    scanned.students[0].status = 1;
    scanned.students[1].status = 1;
    await reread(harness, scanned);

    const request = http.expectOne({ method: 'PUT', url: '/api/groups/5/sessions/2026-12-13' });
    expect(request.request.body.records).toEqual([
      { studentId: 7, status: 1 },
      { studentId: 8, status: 2 },
    ]);
    request.flush(sheet('2026-12-13', true));
  });

  it('marks the rest absent without touching those already marked or asking', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask');
    choice(el, 'سارة محمود', 'حاضر').click();
    choice(el, 'ليلى حسن', 'بعذر').click();
    await harness.fixture.whenStable();

    button(el, 'الباقي غائب').click();
    await harness.fixture.whenStable();
    expect(counts(el)).toBe('حاضر 1 · غائب 1 · بعذر 1 · بدون تسجيل 0');
    expect(choice(el, 'عمر خالد', 'غائب').checked).toBe(true);
    expect(ask).not.toHaveBeenCalled();
    // Nobody is left to fill in.
    expect(button(el, 'الباقي غائب').disabled).toBe(true);
    expect(button(el, 'الكل حاضر').disabled).toBe(true);
  });

  it('keeps a card scanned at the door over «الباقي غائب», but not over a hand-made mark', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    button(el, 'الباقي غائب').click();
    // Looked at again and marked by hand: this one stays as marked.
    choice(el, 'عمر خالد', 'بعذر').click();
    choice(el, 'عمر خالد', 'غائب').click();

    button(el, 'حفظ الحضور').click();
    await harness.fixture.whenStable();
    const scanned = sheet('2026-12-13');
    scanned.students[0].status = 1;
    scanned.students[1].status = 1;
    await reread(harness, scanned);

    const request = http.expectOne({ method: 'PUT', url: '/api/groups/5/sessions/2026-12-13' });
    expect(request.request.body.records).toEqual([
      { studentId: 7, status: 1 },
      { studentId: 8, status: 2 },
      { studentId: 9, status: 2 },
    ]);
    request.flush(sheet('2026-12-13', true));
  });

  it('keeps a late student’s card when a saved sheet is still open and saved again', async () => {
    const saved = sheet('2026-12-13', true);
    const { harness, el } = await open('2026-12-13', saved);
    type(el.querySelector('#session-notes')!, 'الفصل الرابع');
    button(el, 'حفظ الحضور').click();
    await harness.fixture.whenStable();
    // عمر was saved as absent, then came late and scanned his card.
    const late = sheet('2026-12-13', true);
    late.students[1].status = 1;
    await reread(harness, late);

    const request = http.expectOne({ method: 'PUT', url: '/api/groups/5/sessions/2026-12-13' });
    expect(request.request.body.records).toContainEqual({ studentId: 8, status: 1 });
    request.flush(late);
  });

  it('keeps the counts, the only save button and its result together in the bar', async () => {
    const { harness, el } = await open('2026-12-10', sheet('2026-12-10', true));
    const saves = Array.from(el.querySelectorAll('button')).filter(
      (b) => b.textContent!.trim() === 'حفظ الحضور',
    );
    expect(saves.length).toBe(1);
    expect(bar(el).contains(saves[0])).toBe(true);
    expect(el.querySelectorAll('.counts').length).toBe(1);
    expect(bar(el).querySelector('.counts')!.getAttribute('aria-live')).toBe('polite');

    saves[0].click();
    await harness.fixture.whenStable();
    http
      .expectOne('/api/groups/5/sessions/2026-12-10')
      .flush({ errors: { records: ['not_enrolled'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    expect(bar(el).querySelector('[role=alert]')!.textContent).toContain('أحد الطلاب');

    saves[0].click();
    await harness.fixture.whenStable();
    http.expectOne('/api/groups/5/sessions/2026-12-10').flush(sheet('2026-12-10', true));
    await harness.fixture.whenStable();
    expect(bar(el).querySelector('[role=status]')!.textContent).toBe('تم حفظ الحضور.');
  });

  it('takes no marks while saving, so none is lost when the saved sheet comes back', async () => {
    const { harness, el } = await open('2026-12-10', sheet('2026-12-10'));
    const notes = el.querySelector<HTMLTextAreaElement>('#session-notes')!;
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    const locked = () => [
      choice(el, 'عمر خالد', 'حاضر').disabled,
      notes.readOnly,
      button(el, 'الباقي غائب').disabled,
    ];
    choice(el, 'سارة محمود', 'حاضر').click();
    await harness.fixture.whenStable();
    expect(locked()).toEqual([false, false, false]);

    button(el, 'حفظ الحضور').click();
    await new Promise((resolve) => setTimeout(resolve));
    await harness.fixture.whenStable();
    expect(locked()).toEqual([true, true, true]);

    http
      .expectOne('/api/groups/5/sessions/2026-12-10')
      .flush(null, { status: 500, statusText: 'Server Error' });
    await harness.fixture.whenStable();
    expect(locked()).toEqual([false, false, false]);
    expect(choice(el, 'سارة محمود', 'حاضر').checked).toBe(true);
  });

  it('goes to the first student left unmarked from the count', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    choice(el, 'سارة محمود', 'حاضر').click();
    await harness.fixture.whenStable();
    const scrolled: string[] = [];
    for (const row of Array.from(el.querySelectorAll<HTMLElement>('tbody tr'))) {
      row.scrollIntoView = () => scrolled.push(row.querySelector('td')!.textContent!.trim());
    }

    button(el, 'بدون تسجيل 2').click();
    expect(scrolled).toEqual(['عمر خالد']);
    expect(document.activeElement).toBe(choice(el, 'عمر خالد', 'حاضر'));
    // Going there marks nobody.
    await harness.fixture.whenStable();
    expect(counts(el)).toBe('حاضر 1 · غائب 0 · بعذر 0 · بدون تسجيل 2');

    button(el, 'الباقي غائب').click();
    await harness.fixture.whenStable();
    expect(bar(el).querySelector('.counts button')).toBeNull();
  });

  it('shows an employee without the attendance permission the counts only', async () => {
    await signInAs('Employee', []);
    const harness = await RouterTestingHarness.create('/groups/5/attendance/2026-12-13');
    http.expectOne('/api/groups/5').flush(group);
    http.expectOne('/api/groups/5/sessions/2026-12-13').flush(sheet('2026-12-13'));
    await harness.fixture.whenStable();
    const el = harness.routeNativeElement!;
    expect(counts(el)).toBe('حاضر 0 · غائب 0 · بعذر 0 · بدون تسجيل 3');
    expect(bar(el).querySelectorAll('button').length).toBe(0);
    expect(bar(el).textContent).toContain('عرض فقط');
  });

  it('saves an earlier day without reading it again', async () => {
    const { harness, el } = await open('2026-12-10', sheet('2026-12-10', true));
    button(el, 'حفظ الحضور').click();
    await harness.fixture.whenStable();
    const request = http.expectOne('/api/groups/5/sessions/2026-12-10');
    expect(request.request.method).toBe('PUT');
    request.flush(sheet('2026-12-10', true));
  });

  it('shows why saving failed', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    button(el, 'الكل حاضر').click();
    button(el, 'حفظ الحضور').click();
    await harness.fixture.whenStable();
    await reread(harness, sheet('2026-12-13'));
    http
      .expectOne('/api/groups/5/sessions/2026-12-13')
      .flush({ errors: { records: ['not_enrolled'] } }, { status: 400, statusText: 'Bad Request' });
    await harness.fixture.whenStable();
    expect(el.querySelector('[role=alert]')!.textContent).toContain(
      'أحد الطلاب لم يكن في المجموعة في هذا اليوم.',
    );
  });

  it('does not load days in the future or dates that do not exist', async () => {
    const { harness, el } = await open('2026-12-14', null);
    expect(el.querySelector('[role=alert]')!.textContent).toBe(
      'لا يمكن تسجيل حضور ليوم لم يأت بعد.',
    );
    expect(el.querySelector('table')).toBeNull();

    await harness.navigateByUrl('/groups/5/attendance/2026-02-30');
    expect(el.querySelector('[role=alert]')!.textContent).toBe('التاريخ غير صحيح.');
    expect(button(el, 'اليوم السابق').disabled).toBe(true);
  });

  it('moves between days, but not past today', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    expect(button(el, 'اليوم التالي').disabled).toBe(true);

    button(el, 'اليوم السابق').click();
    await harness.fixture.whenStable();
    http.expectOne('/api/groups/5/sessions/2026-12-12').flush(sheet('2026-12-12', true));
    await harness.fixture.whenStable();
    expect(el.querySelector('#sheet-title')!.textContent).toContain('12/12/2026');
    expect(button(el, 'اليوم التالي').disabled).toBe(false);
  });

  describe('with a weekly schedule', () => {
    // Saturday and Tuesday; 2026-12-13 is a Sunday.
    const scheduled: Group = {
      ...group,
      schedules: [
        { day: 6, startTime: '16:00:00', endTime: '17:30:00' },
        { day: 2, startTime: '16:00:00', endTime: '17:30:00' },
      ],
    };

    async function openScheduled(date: string, value: SessionSheet) {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create(`/groups/5/attendance/${date}`);
      http.expectOne('/api/groups/5').flush(scheduled);
      http.expectOne(`/api/groups/5/sessions/${date}`).flush(value);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    it('steps to the group’s previous and next meeting days', async () => {
      const { harness, el } = await openScheduled('2026-12-08', sheet('2026-12-08', true));
      expect(button(el, 'الموعد التالي للمجموعة').disabled).toBe(false);
      expect(el.querySelector('.off-schedule')).toBeNull();

      button(el, 'الموعد السابق للمجموعة').click();
      await harness.fixture.whenStable();
      http.expectOne('/api/groups/5/sessions/2026-12-05').flush(sheet('2026-12-05', true));
      await harness.fixture.whenStable();

      button(el, 'الموعد التالي للمجموعة').click();
      await harness.fixture.whenStable();
      http.expectOne('/api/groups/5/sessions/2026-12-08').flush(sheet('2026-12-08', true));
      await harness.fixture.whenStable();

      // From Tuesday the 8th the next meeting is Saturday the 12th, still not after today.
      button(el, 'الموعد التالي للمجموعة').click();
      await harness.fixture.whenStable();
      http.expectOne('/api/groups/5/sessions/2026-12-12').flush(sheet('2026-12-12', true));
      await harness.fixture.whenStable();
      // The next meeting after that (Tuesday the 15th) is after today.
      expect(button(el, 'الموعد التالي للمجموعة').disabled).toBe(true);
    });

    it('notes a new sheet on a day the group does not meet, and still allows it', async () => {
      const { harness, el } = await openScheduled('2026-12-13', sheet('2026-12-13'));
      const note = el.querySelector('.off-schedule')!;
      expect(note.textContent).toContain('ليس من مواعيد المجموعة (السبت والثلاثاء)');
      expect(button(el, 'حفظ الحضور')).toBeDefined();

      const goNearest = note.querySelector('button')!;
      expect(goNearest.textContent).toContain('12/12/2026');
      goNearest.click();
      await harness.fixture.whenStable();
      http.expectOne('/api/groups/5/sessions/2026-12-12').flush(sheet('2026-12-12'));
      await harness.fixture.whenStable();
      expect(el.querySelector('.off-schedule')).toBeNull();
    });

    it('does not note a day that already has a recorded sheet', async () => {
      const { el } = await openScheduled('2026-12-10', sheet('2026-12-10', true));
      expect(el.querySelector('.off-schedule')).toBeNull();
    });
  });

  describe('cancelled and make-up sessions', () => {
    // 2026-12-12 is a Saturday.
    const saturdays: Group = {
      ...group,
      schedules: [{ day: 6, startTime: '16:00:00', endTime: '17:30:00' }],
    };
    const cancellation: SessionChange = {
      id: 1,
      groupId: 5,
      groupName: 'رياضيات أولى',
      date: '2026-12-12',
      kind: 1,
      reason: 'المدرس مسافر',
      startTime: null,
      endTime: null,
      replacesDate: null,
      createdByName: 'منى',
    };
    const makeUp: SessionChange = {
      ...cancellation,
      id: 2,
      date: '2026-12-13',
      kind: 2,
      reason: null,
      startTime: '17:00:00',
      endTime: '18:30:00',
      replacesDate: '2026-12-12',
    };

    it('shows a cancelled day instead of the sheet, and can take it back', async () => {
      const { harness, el } = await open(
        '2026-12-12',
        { ...sheet('2026-12-12'), cancellation },
        saturdays,
        'Manager',
      );
      expect(el.querySelector('.session-cancelled')!.textContent).toContain('المدرس مسافر');
      expect(el.querySelector('table.attendance')).toBeNull();
      expect(button(el, 'حفظ الحضور')).toBeUndefined();

      vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
      button(el, 'التراجع عن الإلغاء').click();
      await Promise.resolve();
      http
        .expectOne({ method: 'DELETE', url: '/api/groups/5/session-changes/1' })
        .flush(cancellation);
      http.expectOne('/api/groups/5/sessions/2026-12-12').flush(sheet('2026-12-12'));
      await harness.fixture.whenStable();
      expect(el.querySelector('table.attendance')).not.toBeNull();
    });

    it('only says it is cancelled to those who cannot change groups', async () => {
      const { el } = await open('2026-12-12', { ...sheet('2026-12-12'), cancellation }, saturdays);
      expect(el.querySelector('.session-cancelled')).not.toBeNull();
      expect(button(el, 'التراجع عن الإلغاء')).toBeUndefined();
    });

    it('takes attendance in a make-up, on its own day or a cancelled one', async () => {
      const { el } = await open('2026-12-13', { ...sheet('2026-12-13'), makeUp }, saturdays);
      expect(el.querySelector('.off-schedule')).toBeNull();
      const note = el.querySelector('.session-make-up')!;
      expect(note.textContent).toContain('5:00\u00a0م');
      expect(note.textContent).toContain('12/12/2026');
      expect(button(el, 'حفظ الحضور')).toBeDefined();
    });

    it('cancels the day’s session from the sheet while nothing is recorded', async () => {
      const { harness, el } = await open('2026-12-12', sheet('2026-12-12'), saturdays, 'Manager');
      button(el, 'إلغاء هذه الحصة').click();
      await harness.fixture.whenStable();
      expect(el.querySelector<HTMLInputElement>('#cancel-date')!.value).toBe('12/12/2026');
      type(el.querySelector('#cancel-reason')!, 'المدرس مسافر');
      el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
      http.expectOne('/api/groups/5/session-changes/cancel').flush(cancellation);
      http
        .expectOne('/api/groups/5/sessions/2026-12-12')
        .flush({ ...sheet('2026-12-12'), cancellation });
      await harness.fixture.whenStable();
      expect(el.querySelector('.session-cancelled')).not.toBeNull();
    });

    it('does not offer to cancel a recorded day or one outside the schedule', async () => {
      const recorded = await open('2026-12-12', sheet('2026-12-12', true), saturdays, 'Manager');
      expect(button(recorded.el, 'إلغاء هذه الحصة')).toBeUndefined();
      await recorded.harness.navigateByUrl('/groups/5/attendance/2026-12-10');
      http.expectOne('/api/groups/5/sessions/2026-12-10').flush(sheet('2026-12-10'));
      await recorded.harness.fixture.whenStable();
      expect(button(recorded.el, 'إلغاء هذه الحصة')).toBeUndefined();
    });
  });

  it('asks before leaving a day with unsaved changes', async () => {
    const { harness, el } = await open('2026-12-13', sheet('2026-12-13'));
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    choice(el, 'سارة محمود', 'غائب').click();

    button(el, 'اليوم السابق').click();
    await harness.fixture.whenStable();
    expect(ask).toHaveBeenCalledWith(expect.stringContaining('لم تحفظ'), 'خروج بدون حفظ');
    http.expectNone('/api/groups/5/sessions/2026-12-12');
    expect(choice(el, 'سارة محمود', 'غائب').checked).toBe(true);

    ask.mockResolvedValue(true);
    button(el, 'اليوم السابق').click();
    await harness.fixture.whenStable();
    http.expectOne('/api/groups/5/sessions/2026-12-12').flush(sheet('2026-12-12'));
  });

  it('leaves without asking when nothing changed', async () => {
    const { harness, el } = await open('2026-12-10', sheet('2026-12-10', true));
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask');
    el.querySelector<HTMLAnchorElement>('a[href="/groups/5"]')!.click();
    await harness.fixture.whenStable();
    expect(ask).not.toHaveBeenCalled();
    expect(harness.routeNativeElement!.textContent).toContain('group page');
  });

  it('starts no new sheets for an archived group', async () => {
    const archived = { ...group, isActive: false };
    const { el } = await open('2026-12-13', sheet('2026-12-13'), archived);
    expect(el.textContent).toContain('المجموعة مؤرشفة، ولا يمكن تسجيل حصص جديدة لها.');
    expect(el.querySelector('table')).toBeNull();
  });

  it('lets an archived group’s recorded sheet be corrected', async () => {
    const { el } = await open('2026-12-10', sheet('2026-12-10', true), {
      ...group,
      isActive: false,
    });
    expect(el.querySelector('table')).not.toBeNull();
    expect(button(el, 'حفظ الحضور')).toBeDefined();
  });

  it('reports a group that does not belong to the centre', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/groups/5/attendance/2026-12-13');
    http.expectOne('/api/groups/5').flush(null, { status: 404, statusText: 'Not Found' });
    http
      .expectOne('/api/groups/5/sessions/2026-12-13')
      .error(new ProgressEvent('x'), { status: 404 });
    await harness.fixture.whenStable();
    expect(harness.routeNativeElement!.querySelector('[role=alert]')!.textContent).toContain(
      'العنصر غير موجود',
    );
  });
});
