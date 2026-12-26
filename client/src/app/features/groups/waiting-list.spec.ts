import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Group, WaitingEntry } from '../../core/api/models';
import { PermissionKey } from '../../core/permissions';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { useCentre } from '../../testing/centre';
import { answerSessionChanges, signInAs, type } from '../../testing/test-helpers';
import { GroupDetailPage } from './group-detail.page';

const group: Group = {
  id: 5,
  name: 'رياضيات أولى',
  subjectId: 1,
  subjectName: 'رياضيات',
  gradeId: 10,
  gradeName: 'الصف الأول الثانوي',
  teacherId: 21,
  teacherName: 'أحمد علي',
  monthlyFeePiasters: 30000,
  isActive: true,
  activeStudents: 20,
  schedules: [],
  capacity: 20,
  waiting: 2,
};

const waiting: WaitingEntry[] = [
  {
    id: 1,
    studentId: 8,
    studentName: 'كريم سعيد',
    note: 'يفضل ميعاد السبت',
    createdAtUtc: '2026-12-10T10:00:00Z',
    createdByName: 'هبة',
    phone: '201012345678',
    text: 'السلام عليكم\nفيه مكان',
  },
  {
    id: 2,
    studentId: 9,
    studentName: 'سارة محمود',
    note: null,
    createdAtUtc: '2026-12-11T10:00:00Z',
    createdByName: 'هبة',
    phone: null,
    text: 'السلام عليكم',
  },
];

describe('group seats and waiting list', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'groups/:id', component: GroupDetailPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-13' } },
      ],
    });
    useCentre(['billing', 'waiting_list']);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    vi.useRealTimers();
    answerSessionChanges();
    http.verify();
  });

  async function openPage(
    shown: Group = group,
    entries: WaitingEntry[] | null = waiting,
    permissions?: readonly PermissionKey[],
  ) {
    await signInAs('Employee', permissions);
    const harness = await RouterTestingHarness.create('/groups/5');
    http.expectOne('/api/groups/5').flush(shown);
    http.expectOne('/api/groups/5/enrollments').flush([]);
    await harness.fixture.whenStable();
    if (entries) {
      http.expectOne('/api/groups/5/waiting').flush(entries);
    }
    await harness.fixture.whenStable();
    return { harness, el: harness.routeNativeElement! };
  }

  const card = (el: HTMLElement) => el.querySelector<HTMLElement>('app-waiting-list section');
  const button = (el: Element, text: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === text);

  /** Finds a student in the picker and picks them. */
  async function pick(harness: RouterTestingHarness, el: HTMLElement) {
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
  }

  it('shows the seats taken, and says when the group is full', async () => {
    const { el } = await openPage();
    expect(el.querySelector('dl app-seats bdi')!.textContent).toBe('20 / 20');
    expect(el.querySelector('dl app-seats .pill')!.textContent).toBe('مكتملة');
  });

  it('shows only the count, and no waiting list, for a group without a limit', async () => {
    const { el } = await openPage({ ...group, capacity: null, waiting: 0 }, null);
    expect(el.querySelector('dl app-seats')!.textContent!.trim()).toBe('20');
    expect(card(el)).toBeNull();
  });

  it('lists who is waiting in order, without offering a seat while the group is full', async () => {
    const { el } = await openPage();
    const rows = Array.from(card(el)!.querySelectorAll('li'));
    expect(rows.map((r) => r.querySelector('a')!.textContent!.trim())).toEqual([
      'كريم سعيد',
      'سارة محمود',
    ]);
    expect(rows[0].textContent).toContain('يفضل ميعاد السبت');
    expect(rows[0].textContent).toContain('10/12/2026');
    expect(button(card(el)!, 'تسجيل')).toBeUndefined();
    expect(card(el)!.textContent).not.toContain('واتساب');
  });

  it('offers a free seat to the first in line, to enrol or to tell the family', async () => {
    const { harness, el } = await openPage({ ...group, activeStudents: 19 });
    const rows = Array.from(card(el)!.querySelectorAll('li'));
    expect(card(el)!.querySelector('.status')!.textContent).toContain('كريم سعيد');
    expect(button(rows[1], 'تسجيل')).toBeUndefined();
    const link = rows[0].querySelector<HTMLAnchorElement>('a[target=_blank]')!;
    expect(link.href).toContain('201012345678');
    expect(decodeURIComponent(link.href)).toContain('فيه مكان');

    button(rows[0], 'تسجيل')!.click();
    const enroll = http.expectOne('/api/groups/5/enrollments');
    expect(enroll.request.body).toEqual({ studentId: 8, enrolledOn: null });
    enroll.flush({});
    http.expectOne('/api/groups/5').flush({ ...group, waiting: 1 });
    http.expectOne('/api/groups/5/enrollments').flush([]);
    await harness.fixture.whenStable();
    http.expectOne('/api/groups/5/waiting').flush([waiting[1]]);
    await harness.fixture.whenStable();
    expect(card(el)!.querySelectorAll('li')).toHaveLength(1);
  });

  it('takes a student off the list after asking', async () => {
    const { harness, el } = await openPage();
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    button(card(el)!.querySelectorAll('li')[1], 'حذف')!.click();
    await harness.fixture.whenStable();

    expect(ask.mock.calls[0][0]).toContain('سارة محمود');
    const removed = http.expectOne('/api/groups/5/waiting/2');
    expect(removed.request.method).toBe('DELETE');
    removed.flush(waiting[1]);
    http.expectOne('/api/groups/5').flush({ ...group, waiting: 0 });
    http.expectOne('/api/groups/5/enrollments').flush([]);
    await harness.fixture.whenStable();
    expect(card(el)).toBeNull();
  });

  it('only shows the list to who cannot change it', async () => {
    const { el } = await openPage({ ...group, activeStudents: 19 }, waiting, []);
    expect(card(el)!.querySelectorAll('li')).toHaveLength(2);
    expect(card(el)!.querySelector('button')).toBeNull();
    expect(card(el)!.querySelector('a[target=_blank]')).toBeNull();
  });

  it('offers the waiting list when the group turns out to be full', async () => {
    const { harness, el } = await openPage({ ...group, waiting: 0 }, null);
    await pick(harness, el);
    http
      .expectOne('/api/groups/5/enrollments')
      .flush({ errors: { groupId: ['group_full'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();

    const dialog = el.querySelector('app-join-waiting dialog')!;
    expect(dialog.textContent).toContain('كريم سعيد');
    expect(dialog.textContent).toContain('رياضيات أولى');
    expect(el.querySelector('.status.error')).toBeNull();
    type(dialog.querySelector<HTMLInputElement>('#waiting-note')!, ' يفضل السبت ');
    button(dialog, 'إضافة لقائمة الانتظار')!.click();

    const added = http.expectOne('/api/groups/5/waiting');
    expect(added.request.method).toBe('POST');
    expect(added.request.body).toEqual({ studentId: 8, note: 'يفضل السبت' });
    added.flush(waiting[0]);
    http.expectOne('/api/groups/5').flush({ ...group, waiting: 1 });
    http.expectOne('/api/groups/5/enrollments').flush([]);
    await harness.fixture.whenStable();
    http.expectOne('/api/groups/5/waiting').flush([waiting[0]]);
    await harness.fixture.whenStable();
    expect(card(el)!.querySelectorAll('li')).toHaveLength(1);
    expect(dialog.querySelector('form')).toBeNull();
  });

  it('says so when the student is already waiting', async () => {
    const { harness, el } = await openPage({ ...group, waiting: 0 }, null);
    await pick(harness, el);
    http
      .expectOne('/api/groups/5/enrollments')
      .flush({ errors: { groupId: ['group_full'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();
    const dialog = el.querySelector('app-join-waiting dialog')!;
    button(dialog, 'إضافة لقائمة الانتظار')!.click();
    http
      .expectOne('/api/groups/5/waiting')
      .flush({ errors: { studentId: ['duplicate'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();
    expect(dialog.querySelector('.status.error')!.textContent).toBe(
      'الطالب في قائمة انتظار المجموعة بالفعل.',
    );
  });

  it('just says the group is full, without a list, when the plan has none', async () => {
    useCentre(['billing']);
    const { harness, el } = await openPage(group, null);
    expect(card(el)).toBeNull();
    await pick(harness, el);
    http
      .expectOne('/api/groups/5/enrollments')
      .flush({ errors: { groupId: ['group_full'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();
    expect(el.querySelector('.status.error')!.textContent).toContain('المجموعة مكتملة');
    expect(el.querySelector('app-join-waiting')).toBeNull();
  });
});
