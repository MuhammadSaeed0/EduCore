import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Group, ScanResult, SessionChange } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { answerSessionChanges, signInAs } from '../../testing/test-helpers';
import { ScanPage, cardDigits, clockTime, orderForToday } from './scan.page';

// 2026-12-13 is a Sunday (day 0).
const today = '2026-12-13';

const group = (id: number, name: string, schedules: Group['schedules'] = []): Group => ({
  id,
  name,
  subjectId: 1,
  subjectName: 'رياضيات',
  gradeId: 10,
  gradeName: 'الصف الأول الثانوي',
  teacherId: 20,
  teacherName: 'أحمد علي',
  monthlyFeePiasters: 30000,
  isActive: true,
  activeStudents: 3,
  schedules,
});

const evening = group(5, 'رياضيات مساء', [{ day: 0, startTime: '18:00:00', endTime: '19:30:00' }]);
const afternoon = group(6, 'فيزياء عصر', [
  { day: 0, startTime: '15:00:00', endTime: '16:30:00' },
  { day: 3, startTime: '15:00:00', endTime: '16:30:00' },
]);
const monday = group(7, 'كيمياء', [{ day: 1, startTime: '10:00:00', endTime: '11:00:00' }]);

describe('attendance by card', () => {
  it('reads what a scanner or a person typed as digits', () => {
    expect(cardDigits(' 15 - 3\n')).toBe('15-3');
    expect(cardDigits('١٥-٣')).toBe('15-3');
    expect(cardDigits('۱۵-۴')).toBe('15-4');
  });

  it('shows times on a 12-hour clock', () => {
    expect(clockTime('18:00:00')).toBe('6:00 م');
    expect(clockTime('09:05:00')).toBe('9:05 ص');
    expect(clockTime('12:30:00')).toBe('12:30 م');
    expect(clockTime('00:15:00')).toBe('12:15 ص');
  });

  it('lists today’s groups first by start time, and picks the one meeting now', () => {
    const groups = [monday, evening, afternoon];
    const at = (h: number, m = 0) => orderForToday(groups, today, h * 60 + m);

    expect(at(12).ordered.map((r) => r.group.id)).toEqual([6, 5, 7]);
    expect(at(12).ordered[0].startsAt).toBe('15:00:00');
    expect(at(12).ordered[2].startsAt).toBeNull();
    // Before the first group: the next one; half an hour early counts as meeting.
    expect(at(12).current?.id).toBe(6);
    expect(at(14, 40).current?.id).toBe(6);
    expect(at(16, 30).current?.id).toBe(6);
    expect(at(17, 0).current?.id).toBe(5);
    expect(at(19, 0).current?.id).toBe(5);
    // After the last group of the day nothing is chosen.
    expect(at(20).current).toBeNull();
  });

  it('leaves out a cancelled session and counts a make-up as today', () => {
    const change: SessionChange = {
      id: 1,
      groupId: 6,
      groupName: 'فيزياء عصر',
      date: today,
      kind: 1,
      reason: 'إجازة',
      startTime: null,
      endTime: null,
      replacesDate: null,
      createdByName: 'منى',
    };
    const extra: SessionChange = {
      ...change,
      id: 2,
      groupId: 7,
      kind: 2,
      startTime: '12:00:00',
      endTime: '13:00:00',
    };
    const { ordered, current } = orderForToday([monday, evening, afternoon], today, 12 * 60, [
      change,
      extra,
    ]);
    expect(ordered.map((r) => [r.group.id, r.startsAt])).toEqual([
      [7, '12:00:00'],
      [5, '18:00:00'],
      [6, null],
    ]);
    expect(current?.id).toBe(7);
  });

  describe('page', () => {
    let http: HttpTestingController;

    beforeEach(() => {
      TestBed.configureTestingModule({
        providers: [
          provideRouter([{ path: 'attendance/scan', component: ScanPage }]),
          provideHttpClient(),
          provideHttpClientTesting(),
          { provide: Clock, useValue: { today: () => today } },
        ],
      });
      http = TestBed.inject(HttpTestingController);
    });

    afterEach(() => {
      http.verify();
      vi.restoreAllMocks();
    });

    async function open(
      url = '/attendance/scan?group=5',
      groups = [monday, evening, afternoon],
      changes: SessionChange[] = [],
    ) {
      await signInAs('Employee');
      const harness = await RouterTestingHarness.create(url);
      http.expectOne((r) => r.url === '/api/groups').flush(groups);
      answerSessionChanges(changes);
      await harness.fixture.whenStable();
      return { harness, el: harness.routeNativeElement! };
    }

    async function scan(
      harness: RouterTestingHarness,
      el: HTMLElement,
      text: string,
      key = 'Enter',
    ): Promise<void> {
      const input = el.querySelector<HTMLInputElement>('#card-code')!;
      input.value = text;
      input.dispatchEvent(new KeyboardEvent('keydown', { key, cancelable: true }));
      await harness.fixture.whenStable();
    }

    async function answer(harness: RouterTestingHarness, groupId: number, result: ScanResult) {
      const request = http.expectOne(`/api/groups/${groupId}/scan`);
      expect(request.request.method).toBe('POST');
      request.flush(result);
      await harness.fixture.whenStable();
      return request.request.body;
    }

    const shown = (el: HTMLElement) => el.querySelector('.scan-result')!.textContent!.trim();

    it('records each scanned card in the chosen group and says who came', async () => {
      const { harness, el } = await open();
      const select = el.querySelector<HTMLSelectElement>('#scan-group')!;
      expect(select.value).toBe('5');
      expect(Array.from(select.options, (o) => o.textContent!.trim())).toEqual([
        'اختر المجموعة',
        'فيزياء عصر · اليوم 3:00 م',
        'رياضيات مساء · اليوم 6:00 م',
        'كيمياء',
      ]);

      await scan(harness, el, '١٥-٣');
      const body = await answer(harness, 5, {
        outcome: 'Present',
        studentId: 7,
        studentName: 'سارة محمود',
        presentCount: 1,
      });
      expect(body).toEqual({ code: '15-3' });
      expect(shown(el)).toBe('حاضر: سارة محمود');
      expect(el.querySelector('.scan-result')!.classList).toContain('success');
      expect(el.querySelector('.scan-count')!.textContent).toContain('الحاضرون اليوم: 1');
      expect(el.querySelector<HTMLInputElement>('#card-code')!.value).toBe('');
      expect(
        el.querySelector<HTMLAnchorElement>('a[href="/groups/5/attendance/2026-12-13"]'),
      ).not.toBeNull();
    });

    it('refuses students of another group, by name, and unknown cards', async () => {
      const { harness, el } = await open();
      await scan(harness, el, '21-3', 'Tab');
      await answer(harness, 5, {
        outcome: 'NotEnrolled',
        studentId: 8,
        studentName: 'عمر خالد',
        presentCount: 0,
      });
      expect(shown(el)).toBe('عمر خالد غير مسجَّل في مجموعة رياضيات مساء.');
      expect(el.querySelector('.scan-result')!.classList).toContain('error');

      await scan(harness, el, '22-3');
      await answer(harness, 5, {
        outcome: 'UnknownCard',
        studentId: null,
        studentName: null,
        presentCount: 0,
      });
      expect(shown(el)).toContain('الكارت غير معروف');

      await scan(harness, el, '24-9');
      await answer(harness, 5, {
        outcome: 'WrongGroup',
        studentId: 9,
        studentName: 'ليلى حسن',
        presentCount: 0,
        cardGroupName: 'فيزياء عصر',
      });
      expect(shown(el)).toBe('هذا كارت ليلى حسن لمجموعة فيزياء عصر، وليس لمجموعة رياضيات مساء.');
      expect(el.querySelector('.scan-result')!.classList).toContain('error');

      await scan(harness, el, '23-3');
      await answer(harness, 5, {
        outcome: 'AlreadyPresent',
        studentId: 7,
        studentName: 'سارة محمود',
        presentCount: 1,
      });
      expect(shown(el)).toBe('سارة محمود مسجَّل حاضرًا من قبل.');
      expect(el.querySelectorAll('.scan-recent li').length).toBe(4);
    });

    it('ignores the same card read twice in a row, and empty reads', async () => {
      const { harness, el } = await open();
      await scan(harness, el, '15-3');
      await scan(harness, el, ' 15 - 3 ');
      await scan(harness, el, '   ');
      await answer(harness, 5, {
        outcome: 'Present',
        studentId: 7,
        studentName: 'سارة محمود',
        presentCount: 1,
      });
      http.expectNone('/api/groups/5/scan');
    });

    it('sends cards read quickly one after another, in order', async () => {
      const { harness, el } = await open();
      await scan(harness, el, '21-3');
      await scan(harness, el, '22-3');
      const first = http.match('/api/groups/5/scan');
      expect(first.length).toBe(1);
      expect(first[0].request.body).toEqual({ code: '21-3' });
      first[0].flush({ outcome: 'Present', studentId: 7, studentName: 'سارة', presentCount: 1 });
      await harness.fixture.whenStable();
      const body = await answer(harness, 5, {
        outcome: 'Present',
        studentId: 8,
        studentName: 'عمر',
        presentCount: 2,
      });
      expect(body).toEqual({ code: '22-3' });
    });

    it('shows why a scan failed', async () => {
      const { harness, el } = await open();
      await scan(harness, el, '15-3');
      http
        .expectOne('/api/groups/5/scan')
        .flush({ errors: { groupId: ['archived'] } }, { status: 400, statusText: 'Bad Request' });
      await harness.fixture.whenStable();
      expect(shown(el)).toBe('العنصر المختار مؤرشف.');
    });

    it('waits for a group before scanning', async () => {
      // No group meets on this Sunday, and none was asked for.
      const { harness, el } = await open('/attendance/scan', [monday]);
      const select = el.querySelector<HTMLSelectElement>('#scan-group')!;
      const input = el.querySelector<HTMLInputElement>('#card-code')!;
      expect(select.value).toBe('');
      expect(input.disabled).toBe(true);
      expect(shown(el)).toBe('اختر المجموعة أولًا.');

      select.value = '7';
      select.dispatchEvent(new Event('change'));
      await harness.fixture.whenStable();
      expect(input.disabled).toBe(false);
      expect(shown(el)).toBe('جاهز للمسح.');
    });
  });
});
