import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef, Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Group, SessionChange } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { useCentre } from '../../testing/centre';
import { choose, signInAs } from '../../testing/test-helpers';
import { findConflicts, slotsOf } from './timetable';
import { TimetablePage } from './timetable.page';

@Component({ template: '' })
class EmptyPage {}

function group(
  id: number,
  name: string,
  teacher: [number, string],
  grade: [number, string],
  subject: [number, string],
  schedules: [Group['schedules'][number]['day'], string, string][],
  isActive = true,
): Group {
  return {
    id,
    name,
    teacherId: teacher[0],
    teacherName: teacher[1],
    gradeId: grade[0],
    gradeName: grade[1],
    subjectId: subject[0],
    subjectName: subject[1],
    monthlyFeePiasters: 20000,
    isActive,
    activeStudents: 5,
    schedules: schedules.map(([day, startTime, endTime]) => ({ day, startTime, endTime })),
  };
}

const ahmed: [number, string] = [20, 'أحمد علي'];
const mona: [number, string] = [21, 'منى فؤاد'];
const first: [number, string] = [10, 'الصف الأول الثانوي'];
const second: [number, string] = [11, 'الصف الثاني الثانوي'];
const maths: [number, string] = [1, 'رياضيات'];
const physics: [number, string] = [2, 'فيزياء'];

const groups: Group[] = [
  group(1, 'رياضيات أولى', ahmed, first, maths, [
    [6, '16:00:00', '17:30:00'],
    [1, '16:00:00', '17:30:00'],
  ]),
  // Same hour as رياضيات أولى on Saturday, another teacher: no conflict.
  group(2, 'فيزياء أولى', mona, first, physics, [
    [6, '16:30:00', '18:00:00'],
    [2, '18:00:00', '19:30:00'],
  ]),
  // Saturday overlaps رياضيات أولى for the same teacher; Monday starts as it ends.
  group(3, 'رياضيات ثانية', ahmed, second, maths, [
    [6, '17:00:00', '18:30:00'],
    [1, '17:30:00', '19:00:00'],
  ]),
  group(4, 'مؤرشفة', ahmed, first, maths, [[0, '15:00:00', '16:00:00']], false),
];

describe('timetable', () => {
  it('reads the week from Saturday and finds a teacher booked twice at once', () => {
    const slots = slotsOf(groups.filter((g) => g.isActive));
    expect(slots.map((s) => `${s.day} ${s.start} ${s.groupId}`)).toEqual([
      '6 16:00:00 1',
      '6 16:30:00 2',
      '6 17:00:00 3',
      '1 16:00:00 1',
      '1 17:30:00 3',
      '2 18:00:00 2',
    ]);
    const conflicts = findConflicts(slots);
    expect(conflicts.map((c) => [c.teacherId, c.day, c.first.groupId, c.second.groupId])).toEqual([
      [20, 6, 1, 3],
    ]);
  });

  it('counts a session inside another and three at once, but not other days', () => {
    const slots = slotsOf([
      group(1, 'أ', ahmed, first, maths, [[3, '15:00:00', '19:00:00']]),
      group(2, 'ب', ahmed, first, maths, [[3, '16:00:00', '17:00:00']]),
      group(3, 'ج', ahmed, first, maths, [
        [3, '16:30:00', '18:00:00'],
        [4, '16:30:00', '18:00:00'],
      ]),
    ]);
    expect(findConflicts(slots).map((c) => `${c.first.groupId}-${c.second.groupId}`)).toEqual([
      '1-2',
      '1-3',
      '2-3',
    ]);
  });
});

describe('timetable page', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: 'timetable', component: TimetablePage },
          { path: 'groups/:id', component: EmptyPage },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
        // A Monday.
        { provide: Clock, useValue: { today: () => '2026-12-14' } },
      ],
    });
    useCentre(undefined, { logoUrl: '/api/branding/logo' });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const week = (from: string, to: string) => `/api/session-changes?from=${from}&to=${to}`;

  async function open(value: Group[] = groups, changes: SessionChange[] = []) {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/timetable');
    http.expectOne('/api/groups').flush(value);
    http.expectOne(week('2026-12-12', '2026-12-18')).flush(changes);
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  const texts = (el: Element, selector: string) =>
    Array.from(el.querySelectorAll(selector)).map((e) => e.textContent!.trim());
  const gridSlots = (el: Element, day: number, hour: number) =>
    texts(el, `.timetable-grid tr[data-hour="${hour}"] td[data-day="${day}"] .slot-name`);

  it('lays the week out by day and starting hour, each session linking to its group', async () => {
    const { el } = await open();
    expect(texts(el, '.timetable-grid thead .day-name')).toEqual(['السبت', 'الاثنين', 'الثلاثاء']);
    expect(texts(el, '.timetable-grid thead .day-date')).toEqual(['12/12', '14/12', '15/12']);
    expect(texts(el, '.timetable-grid thead th.today .day-name')).toEqual(['الاثنين']);
    expect(texts(el, '.timetable-grid th.hour')).toEqual([
      '4:00\u00a0م',
      '5:00\u00a0م',
      '6:00\u00a0م',
    ]);
    expect(gridSlots(el, 6, 16)).toEqual(['رياضيات أولى', 'فيزياء أولى']);
    expect(gridSlots(el, 6, 17)).toEqual(['رياضيات ثانية']);
    expect(gridSlots(el, 1, 17)).toEqual(['رياضيات ثانية']);
    expect(gridSlots(el, 2, 18)).toEqual(['فيزياء أولى']);

    const slot = el.querySelector<HTMLAnchorElement>('.timetable-grid [data-slot="2-6-16:30:00"]')!;
    expect(slot.querySelector('.slot-time')!.textContent!.trim()).toBe('4:30\u00a0م - 6:00\u00a0م');
    expect(slot.querySelector('.slot-meta')!.textContent!.trim()).toBe(
      'منى فؤاد · الصف الأول الثانوي',
    );
    expect(slot.getAttribute('href')).toBe('/groups/2');
    // Archived groups are left out, even if sent.
    expect(el.textContent).not.toContain('مؤرشفة');
  });

  it('lists and marks a teacher booked twice at once', async () => {
    const { el } = await open();
    expect(texts(el, '.timetable-conflicts li')).toEqual([
      'أحمد علي، يوم السبت: رياضيات أولى 4:00\u00a0م - 5:30\u00a0م ورياضيات ثانية 5:00\u00a0م - 6:30\u00a0م',
    ]);
    const marked = Array.from(el.querySelectorAll('.timetable-grid .slot.conflict')).map((a) =>
      a.getAttribute('data-slot'),
    );
    expect(marked).toEqual(['1-6-16:00:00', '3-6-17:00:00']);
    expect(texts(el, '.timetable-grid .slot.conflict .slot-flag')).toEqual(['تعارض', 'تعارض']);
    // Touching ends on Monday are fine.
    expect(el.querySelector('.timetable-grid [data-slot="3-1-17:30:00"]')!.classList).not.toContain(
      'conflict',
    );
  });

  it('filters by teacher, grade and subject', async () => {
    const { harness, el } = await open();
    const teacher = el.querySelector<HTMLSelectElement>('#timetable-teacher')!;
    expect(Array.from(teacher.options).map((o) => o.textContent!.trim())).toEqual([
      'الكل',
      'أحمد علي',
      'منى فؤاد',
    ]);

    choose(teacher, 'منى فؤاد');
    await harness.fixture.whenStable();
    expect(texts(el, '.timetable-grid thead .day-name')).toEqual(['السبت', 'الثلاثاء']);
    expect(texts(el, '.timetable-grid .slot-name')).toEqual(['فيزياء أولى', 'فيزياء أولى']);
    // Her sessions clash with no one.
    expect(el.querySelector('.timetable-conflicts')).toBeNull();

    choose(teacher, 'الكل');
    choose(el.querySelector<HTMLSelectElement>('#timetable-grade')!, 'الصف الثاني الثانوي');
    await harness.fixture.whenStable();
    expect(texts(el, '.timetable-grid .slot-name')).toEqual(['رياضيات ثانية', 'رياضيات ثانية']);
    // The clash is with a group of another grade, still listed and marked.
    expect(texts(el, '.timetable-conflicts li').length).toBe(1);
    expect(el.querySelector('.timetable-grid [data-slot="3-6-17:00:00"]')!.classList).toContain(
      'conflict',
    );

    choose(el.querySelector<HTMLSelectElement>('#timetable-grade')!, 'الكل');
    choose(el.querySelector<HTMLSelectElement>('#timetable-subject')!, 'فيزياء');
    await harness.fixture.whenStable();
    expect(texts(el, '.timetable-grid .slot-name')).toEqual(['فيزياء أولى', 'فيزياء أولى']);

    choose(el.querySelector<HTMLSelectElement>('#timetable-grade')!, 'الصف الثاني الثانوي');
    await harness.fixture.whenStable();
    expect(el.querySelector('.timetable-grid')).toBeNull();
    expect(el.querySelector('.timetable-empty')!.textContent!.trim()).toBe(
      'لا توجد حصص تطابق الاختيار.',
    );
    expect(
      Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === 'طباعة')!
        .disabled,
    ).toBe(true);
  });

  it('shows one day at a time on phones, today first, ordered by start time', async () => {
    const { el } = await open();
    const tabs = Array.from(el.querySelectorAll<HTMLButtonElement>('.timetable-days [role=tab]'));
    expect(tabs.map((t) => t.firstChild!.textContent!.trim())).toEqual([
      'السبت',
      'الأحد',
      'الاثنين',
      'الثلاثاء',
      'الأربعاء',
      'الخميس',
      'الجمعة',
    ]);
    expect(tabs.map((t) => t.querySelector('.count')!.textContent)).toEqual([
      '3',
      '0',
      '2',
      '1',
      '0',
      '0',
      '0',
    ]);
    const selected = () => el.querySelector('.timetable-days [aria-selected=true]')!;
    const panel = () => texts(el, '#day-panel .slot-name');
    expect(selected().id).toBe('day-tab-1');
    expect(el.querySelector('#day-panel')!.getAttribute('aria-labelledby')).toBe('day-tab-1');
    expect(panel()).toEqual(['رياضيات أولى', 'رياضيات ثانية']);

    tabs[0].click();
    TestBed.inject(ApplicationRef).tick();
    expect(panel()).toEqual(['رياضيات أولى', 'فيزياء أولى', 'رياضيات ثانية']);
    expect(el.querySelectorAll('#day-panel .slot.conflict').length).toBe(2);

    // Left is the next day in right-to-left text.
    const tablist = el.querySelector('.timetable-days [role=tablist]')!;
    tablist.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft', bubbles: true }));
    TestBed.inject(ApplicationRef).tick();
    expect(selected().id).toBe('day-tab-0');
    expect(document.activeElement).toBe(selected());
    expect(texts(el, '#day-panel li')).toEqual(['لا توجد حصص يوم الأحد.']);
    tablist.dispatchEvent(new KeyboardEvent('keydown', { key: 'End', bubbles: true }));
    TestBed.inject(ApplicationRef).tick();
    expect(selected().id).toBe('day-tab-5');
    tablist.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
    TestBed.inject(ApplicationRef).tick();
    expect(selected().id).toBe('day-tab-4');
    expect(tabs.filter((t) => t.tabIndex === 0)).toEqual([selected()]);
  });

  it('prints on a landscape page under the centre’s name and logo', async () => {
    const print = vi.spyOn(window, 'print').mockImplementation(() => undefined);
    try {
      const { harness, el } = await open();
      const head = el.querySelector('.timetable-print-head')!;
      expect(head.querySelector('.centre-name')!.textContent).toBe('سنتر النور');
      expect(head.querySelector('img.logo')!.getAttribute('src')).toBe('/api/branding/logo');
      const landscape = () =>
        Array.from(document.head.querySelectorAll('style')).some((s) =>
          s.textContent!.includes('A4 landscape'),
        );
      expect(landscape()).toBe(true);

      choose(el.querySelector<HTMLSelectElement>('#timetable-teacher')!, 'أحمد علي');
      await harness.fixture.whenStable();
      expect(head.querySelector('.filters')!.textContent).toBe('المدرس: أحمد علي');
      Array.from(el.querySelectorAll('button'))
        .find((b) => b.textContent!.trim() === 'طباعة')!
        .click();
      expect(print).toHaveBeenCalledTimes(1);
      // Laid out as printed, to be fitted to one page, until printing ends.
      const sheet = el.querySelector<HTMLElement>('.timetable-sheet')!;
      expect(sheet.classList).toContain('print-fit');
      expect(sheet.style.zoom).toBe('1');
      expect(sheet.contains(head)).toBe(true);
      expect(sheet.querySelector('.timetable-grid')).not.toBeNull();
      expect(sheet.querySelector('.timetable-days, .timetable-conflicts, select')).toBeNull();
      window.dispatchEvent(new Event('afterprint'));
      expect(sheet.classList).not.toContain('print-fit');
      expect(sheet.style.zoom).toBe('');
      // The browser's own print command is fitted too.
      window.dispatchEvent(new Event('beforeprint'));
      expect(sheet.classList).toContain('print-fit');
      window.dispatchEvent(new Event('afterprint'));

      await harness.navigateByUrl('/groups/1');
      expect(landscape()).toBe(false);
      // Gone with the page: printing elsewhere is left alone.
      window.dispatchEvent(new Event('beforeprint'));
      expect(sheet.classList).not.toContain('print-fit');
    } finally {
      print.mockRestore();
    }
  });

  describe('with cancelled and make-up sessions', () => {
    const cancelled: SessionChange = {
      id: 7,
      groupId: 3,
      groupName: 'رياضيات ثانية',
      date: '2026-12-12',
      kind: 1,
      reason: 'المدرس مسافر',
      startTime: null,
      endTime: null,
      replacesDate: null,
      createdByName: 'منى',
    };
    const makeUp: SessionChange = {
      ...cancelled,
      id: 8,
      date: '2026-12-15',
      kind: 2,
      reason: null,
      startTime: '17:00:00',
      endTime: '18:30:00',
      replacesDate: '2026-12-12',
    };

    it('marks a cancelled session, which no longer clashes, and shows the make-up', async () => {
      const { el } = await open(groups, [cancelled, makeUp]);
      const slot = el.querySelector('.timetable-grid [data-slot="3-6-17:00:00"]')!;
      expect(slot.classList).toContain('cancelled');
      expect(slot.querySelector('.slot-flag')!.textContent!.trim()).toBe('ملغية');
      expect(slot.getAttribute('title')).toBe('المدرس مسافر');
      expect(el.querySelector('.timetable-conflicts')).toBeNull();
      expect(gridSlots(el, 2, 17)).toEqual(['رياضيات ثانية']);
      expect(texts(el, '.timetable-grid [data-slot="m-8"] .slot-flag')).toEqual(['تعويضية']);
      // Cancelled ones are not counted among the day's sessions.
      expect(texts(el, '#day-tab-6 .count')).toEqual(['2']);
      expect(texts(el, '#day-tab-2 .count')).toEqual(['2']);
      // Printed with its dates only because this week differs from the usual one.
      expect(el.querySelector('.timetable-sheet')!.classList).toContain('dated');
    });

    it('finds a make-up that clashes with the teacher’s other session', async () => {
      const { el } = await open(groups, [
        { ...makeUp, date: '2026-12-14', startTime: '16:30:00', endTime: '17:00:00' },
      ]);
      // The make-up is on a day its group also meets, right after: only the first pair clashes.
      expect(texts(el, '.timetable-conflicts li').length).toBe(2);
      expect(el.querySelector('.timetable-grid [data-slot="m-8"]')!.classList).toContain(
        'conflict',
      );
    });

    it('moves between weeks, each with its own changes', async () => {
      const { harness, el } = await open(groups, [cancelled]);
      const press = async (label: string) => {
        Array.from(el.querySelectorAll('button'))
          .find((b) => b.getAttribute('aria-label') === label || b.textContent!.trim() === label)!
          .click();
        await harness.fixture.whenStable();
      };
      expect(el.querySelector('.week-range')!.textContent).toContain('12/12/2026');
      await press('الأسبوع التالي');
      expect(el.querySelector('.week-range')!.textContent).toContain('19/12/2026');
      http.expectOne(week('2026-12-19', '2026-12-25')).flush([]);
      await harness.fixture.whenStable();
      expect(el.querySelector('.slot.cancelled')).toBeNull();
      expect(el.querySelector('.timetable-grid th.today')).toBeNull();
      expect(texts(el, '.timetable-conflicts li').length).toBe(1);
      expect(el.querySelector('.timetable-sheet')!.classList).not.toContain('dated');

      await press('هذا الأسبوع');
      http.expectOne(week('2026-12-12', '2026-12-18')).flush([cancelled]);
      await harness.fixture.whenStable();
      expect(el.querySelector('.slot.cancelled')).not.toBeNull();
      await press('الأسبوع السابق');
      http
        .expectOne(week('2026-12-05', '2026-12-11'))
        .flush(null, { status: 500, statusText: 'Server Error' });
      await harness.fixture.whenStable();
      // The usual week is shown, saying what is missing from it.
      expect(texts(el, '.status.warning')[0]).toContain('الحصص الملغية والتعويضية');
      expect(gridSlots(el, 6, 17)).toEqual(['رياضيات ثانية']);
    });
  });

  it('says when no group has times yet', async () => {
    const { el } = await open([{ ...groups[0], schedules: [] }]);
    expect(el.querySelector('.timetable-empty')!.textContent!.trim()).toBe(
      'لا توجد مواعيد للمجموعات بعد. أضف المواعيد من صفحة كل مجموعة.',
    );
    expect(el.querySelector('.timetable-conflicts')).toBeNull();
  });
});
