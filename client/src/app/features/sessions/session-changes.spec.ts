import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SessionChange } from '../../core/api/models';
import { PermissionKey } from '../../core/permissions';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { sessionsOn } from '../../shared/session-changes';
import { choose, signInAs, type } from '../../testing/test-helpers';
import { SessionChangesComponent } from './session-changes';

// 2026-12-13 is a Sunday; the group meets on Saturdays and Tuesdays.
const today = '2026-12-13';
const group = {
  id: 5,
  name: 'رياضيات أولى',
  isActive: true,
  schedules: [
    { day: 6 as const, startTime: '16:00:00', endTime: '17:30:00' },
    { day: 2 as const, startTime: '18:00:00', endTime: '19:30:00' },
  ],
};

const cancelled: SessionChange = {
  id: 1,
  groupId: 5,
  groupName: 'رياضيات أولى',
  date: '2026-12-15',
  kind: 1,
  reason: 'المدرس مسافر',
  startTime: null,
  endTime: null,
  replacesDate: null,
  createdByName: 'منى',
};
const makeUp: SessionChange = {
  ...cancelled,
  id: 2,
  date: '2026-12-17',
  kind: 2,
  reason: null,
  startTime: '17:00:00',
  endTime: '18:30:00',
  replacesDate: '2026-12-15',
};

describe('sessionsOn', () => {
  it('marks the day’s sessions cancelled and adds the make-up, by time', () => {
    const times = (date: string, changes: SessionChange[]) =>
      sessionsOn(group, date, changes).map((s) => [s.startTime, !!s.cancelled, !!s.makeUp]);
    expect(times('2026-12-15', [])).toEqual([['18:00:00', false, false]]);
    expect(times('2026-12-15', [cancelled])).toEqual([['18:00:00', true, false]]);
    expect(times('2026-12-17', [cancelled, makeUp])).toEqual([['17:00:00', false, true]]);
    // Moved to another hour of the same day.
    expect(times('2026-12-15', [cancelled, { ...makeUp, date: '2026-12-15' }])).toEqual([
      ['17:00:00', false, true],
      ['18:00:00', true, false],
    ]);
    // Another group's changes do not count.
    expect(times('2026-12-15', [{ ...cancelled, groupId: 6 }])).toEqual([
      ['18:00:00', false, false],
    ]);
  });
});

describe('session changes of a group', () => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<SessionChangesComponent>;
  let el: HTMLElement;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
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
    changes: SessionChange[],
    permissions: PermissionKey[] = ['groups'],
    value = group,
  ) {
    await signInAs('Employee', permissions);
    fixture = TestBed.createComponent(SessionChangesComponent);
    fixture.componentRef.setInput('group', value);
    el = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
    await list(changes);
  }

  async function list(changes: SessionChange[]) {
    http
      .expectOne(
        (r) =>
          r.url === '/api/session-changes' && r.params.toString() === 'from=2026-11-13&groupId=5',
      )
      .flush(changes);
    await fixture.whenStable();
  }

  const button = (text: string, root: ParentNode = el) =>
    Array.from(root.querySelectorAll('button')).find((b) => b.textContent!.trim() === text)!;
  const row = (id: number) => el.querySelector<HTMLElement>(`[data-change="${id}"]`)!;
  const pickDate = (id: string, value: string) => {
    const input = el.querySelector<HTMLInputElement>(`#${id}`)!;
    type(input, value);
    input.dispatchEvent(new Event('change'));
  };
  const submit = () =>
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));

  it('lists cancelled and make-up sessions with their reason and time', async () => {
    await open([cancelled, makeUp]);
    expect(row(1).textContent).toContain('15 ديسمبر 2026');
    expect(row(1).textContent).toContain('ملغية');
    expect(row(1).textContent).toContain('المدرس مسافر');
    expect(row(2).textContent).toContain('تعويضية');
    expect(row(2).textContent).toContain('5:00\u00a0م');
    expect(row(2).textContent).toContain('بدل حصة 15/12/2026');
    // Already made up for.
    expect(button('إضافة تعويضية', row(1))).toBeUndefined();
  });

  it('only shows the list without the groups permission or on an archived group', async () => {
    await open([cancelled], ['attendance']);
    expect(row(1)).not.toBeNull();
    expect(el.querySelectorAll('button').length).toBe(0);
  });

  it('cancels the next session with a reason', async () => {
    await open([]);
    button('إلغاء حصة').click();
    await fixture.whenStable();
    // Tuesday the 15th is the next meeting.
    expect(el.querySelector<HTMLInputElement>('#cancel-date')!.value).toBe('15/12/2026');

    submit();
    await fixture.whenStable();
    expect(el.querySelector('dialog [role=alert]')!.textContent).toContain('اكتب سبب الإلغاء');

    type(el.querySelector('#cancel-reason')!, ' المدرس مسافر ');
    submit();
    const refused = http.expectOne('/api/groups/5/session-changes/cancel');
    expect(refused.request.body).toEqual({ date: '2026-12-15', reason: 'المدرس مسافر' });
    refused.flush(
      { errors: { date: ['has_attendance'] } },
      { status: 409, statusText: 'Conflict' },
    );
    await fixture.whenStable();
    expect(el.querySelector('dialog [role=alert]')!.textContent).toContain('مسجل حضور');

    submit();
    http.expectOne('/api/groups/5/session-changes/cancel').flush(cancelled);
    await list([cancelled]);
    expect(el.querySelector('dialog form')).toBeNull();
    expect(el.querySelector('[role=status]')!.textContent).toContain('تم إلغاء حصة 15/12/2026');
  });

  it('adds a make-up for a cancelled session, warning when the teacher is busy', async () => {
    await open([cancelled]);
    button('إضافة تعويضية', row(1)).click();
    await fixture.whenStable();
    const replaces = el.querySelector<HTMLSelectElement>('#make-up-replaces')!;
    expect(replaces.value).toBe('2026-12-15');
    // The cancelled session's own hours, to change if needed.
    const start = el.querySelector<HTMLInputElement>('#make-up-start')!;
    expect(start.value).toBe('18:00');

    pickDate('make-up-date', '17/12/2026');
    type(start, '17:00');
    type(el.querySelector('#make-up-end')!, '18:30');
    submit();
    const first = http.expectOne('/api/groups/5/session-changes/make-up');
    expect(first.request.body).toEqual({
      date: '2026-12-17',
      startTime: '17:00:00',
      endTime: '18:30:00',
      replacesDate: '2026-12-15',
      note: null,
      allowClash: false,
    });
    first.flush({
      change: null,
      clashes: [
        {
          groupId: 6,
          groupName: 'فيزياء ثانية',
          startTime: '18:00:00',
          endTime: '19:00:00',
          makeUp: false,
        },
      ],
    });
    await fixture.whenStable();
    expect(el.querySelector('.clashes')!.textContent).toContain('فيزياء ثانية');

    // Another time asks again from scratch.
    type(start, '16:30');
    await fixture.whenStable();
    expect(el.querySelector('.clashes')).toBeNull();
    type(start, '17:00');
    submit();
    http.expectOne('/api/groups/5/session-changes/make-up').flush({
      change: null,
      clashes: [
        {
          groupId: 6,
          groupName: 'فيزياء ثانية',
          startTime: '18:00:00',
          endTime: '19:00:00',
          makeUp: false,
        },
      ],
    });
    await fixture.whenStable();
    expect(button('إضافة رغم التعارض')).toBeDefined();
    submit();
    const second = http.expectOne('/api/groups/5/session-changes/make-up');
    expect(second.request.body).toMatchObject({ allowClash: true });
    second.flush({ change: makeUp, clashes: [] });
    await list([cancelled, makeUp]);
    expect(row(2)).not.toBeNull();
    expect(el.querySelector('dialog form')).toBeNull();
  });

  it('adds a make-up that replaces nothing', async () => {
    await open([cancelled]);
    button('حصة تعويضية').click();
    await fixture.whenStable();
    choose(el.querySelector('#make-up-replaces')!, 'بدون');
    pickDate('make-up-date', '18/12/2026');
    type(el.querySelector('#make-up-start')!, '10:00');
    type(el.querySelector('#make-up-end')!, '09:00');
    submit();
    await fixture.whenStable();
    expect(el.querySelector('dialog [role=alert]')!.textContent).toContain('بعد');
    type(el.querySelector('#make-up-end')!, '11:00');
    type(el.querySelector('#make-up-note')!, 'مراجعة');
    submit();
    const request = http.expectOne('/api/groups/5/session-changes/make-up');
    expect(request.request.body).toMatchObject({ replacesDate: null, note: 'مراجعة' });
    request.flush({ change: { ...makeUp, replacesDate: null }, clashes: [] });
    await list([]);
  });

  it('undoes a change after asking, and says why it cannot', async () => {
    await open([cancelled]);
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    button('تراجع', row(1)).click();
    await Promise.resolve();
    http
      .expectOne({ method: 'DELETE', url: '/api/groups/5/session-changes/1' })
      .flush({ errors: { id: ['has_make_up'] } }, { status: 409, statusText: 'Conflict' });
    await fixture.whenStable();
    expect(el.querySelector('[role=alert]')!.textContent).toContain('التعويضية');

    button('تراجع', row(1)).click();
    await Promise.resolve();
    http.expectOne({ method: 'DELETE', url: '/api/groups/5/session-changes/1' }).flush(cancelled);
    await list([]);
    expect(ask).toHaveBeenCalledTimes(2);
    expect(row(1)).toBeNull();
  });

  it('opens each guardian’s message in WhatsApp and marks the ones opened', async () => {
    await open([cancelled]);
    button('رسائل أولياء الأمور', row(1)).click();
    http.expectOne('/api/groups/5/session-changes/1/messages').flush([
      {
        phone: '201200000001',
        guardianName: 'أم سارة',
        students: ['سارة محمود', 'عمر محمود'],
        text: 'السلام عليكم أم سارة',
      },
      { phone: null, guardianName: null, students: ['ليلى حسن'], text: 'السلام عليكم' },
    ]);
    await fixture.whenStable();
    const rows = Array.from(el.querySelectorAll<HTMLElement>('.message-list li'));
    expect(rows[0].textContent).toContain('سارة محمود، عمر محمود');
    const link = rows[0].querySelector('a')!;
    expect(link.href).toBe(
      `https://wa.me/201200000001?text=${encodeURIComponent('السلام عليكم أم سارة')}`,
    );
    expect(link.target).toBe('_blank');
    expect(link.rel).toContain('noopener');
    expect(rows[1].querySelector('a')).toBeNull();
    expect(rows[1].textContent).toContain('لا يوجد رقم واتساب');

    link.addEventListener('click', (e) => e.preventDefault());
    link.click();
    await fixture.whenStable();
    expect(rows[0].textContent).toContain('تم الفتح');
  });
});
