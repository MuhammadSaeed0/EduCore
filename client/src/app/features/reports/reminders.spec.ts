import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  CanActivateFn,
  Route,
  RouterStateSnapshot,
  provideRouter,
} from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Observable, firstValueFrom, isObservable } from 'rxjs';
import { routes } from '../../app.routes';
import { LastReminder, ReminderList, ReminderRow } from '../../core/api/reminders.api';
import { Feature } from '../../core/features';
import { Clock } from '../../shared/clock';
import { whatsAppLink } from '../../shared/whatsapp-reminder';
import { useCentre } from '../../testing/centre';
import { choose, pickMonth, shownMonth, signInAs } from '../../testing/test-helpers';
import { RemindersPage } from './reminders.page';

const reminded = (id: number, more: Partial<LastReminder> = {}): LastReminder => ({
  id,
  createdAtUtc: '2026-12-20T14:30:00',
  byName: 'منى',
  amountPiasters: 40000,
  undoSeconds: 0,
  ...more,
});

const family: ReminderRow = {
  whatsAppNumber: '201012345678',
  phone: '01012345678',
  guardianName: 'محمود علي',
  students: [
    { id: 7, fullName: 'أحمد محمود', isActive: true, remainingPiasters: 60000, reminded: false },
    { id: 8, fullName: 'سارة محمود', isActive: false, remainingPiasters: 30000, reminded: false },
  ],
  remainingPiasters: 90000,
  last: null,
};
const landline: ReminderRow = {
  whatsAppNumber: null,
  phone: '0223456789',
  guardianName: null,
  students: [
    { id: 9, fullName: 'علي حسن', isActive: true, remainingPiasters: 70000, reminded: false },
  ],
  remainingPiasters: 70000,
  last: null,
};
const done: ReminderRow = {
  whatsAppNumber: '201112345678',
  phone: '01112345678',
  guardianName: 'هاني سمير',
  students: [
    { id: 10, fullName: 'كريم هاني', isActive: true, remainingPiasters: 50000, reminded: true },
  ],
  remainingPiasters: 50000,
  last: reminded(3),
};
const small: ReminderRow = {
  whatsAppNumber: '201212345678',
  phone: '01212345678',
  guardianName: 'نادية فؤاد',
  students: [
    { id: 11, fullName: 'يوسف عادل', isActive: true, remainingPiasters: 20000, reminded: false },
  ],
  remainingPiasters: 20000,
  last: null,
};

/** The family after one message that named them all. */
const withReminder = (row: ReminderRow, last: LastReminder): ReminderRow => ({
  ...row,
  students: row.students.map((s) => ({ ...s, reminded: true })),
  last,
});

const list = (rows: ReminderRow[], month = '2026-12-01'): ReminderList => ({ month, rows });
const everyone = [family, landline, done, small];

describe('monthly reminders', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'reports/reminders', component: RemindersPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: Clock, useValue: { today: () => '2026-12-25' } },
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const url = '/api/reminders?month=2026-12';

  async function open(rows = everyone) {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/reports/reminders');
    http.expectOne(url).flush(list(rows));
    await harness.fixture.whenStable();
    return { el: harness.routeNativeElement!, settle: () => harness.fixture.whenStable() };
  }

  const text = (el: Element, selector: string) =>
    el.querySelector(selector)?.textContent?.replace(/\s+/g, ' ').trim();
  /** The first student of every row shown. */
  const shown = (el: Element) =>
    Array.from(el.querySelectorAll('tr[data-student]')).map((r) =>
      Number(r.getAttribute('data-student')),
    );
  const row = (el: Element, student: number) =>
    el.querySelector<HTMLElement>(`tr[data-student="${student}"]`)!;
  const openButton = (el: Element, student: number) =>
    row(el, student).querySelector<HTMLButtonElement>('button.open-whatsapp');
  const undoButton = (el: Element, student: number) =>
    row(el, student).querySelector<HTMLButtonElement>('button.undo');
  const nextButton = (el: Element) => el.querySelector<HTMLButtonElement>('button.next')!;

  function mockTab() {
    const tab = { opener: {} as unknown, location: { href: '' }, close: vi.fn() };
    vi.spyOn(window, 'open').mockReturnValue(tab as unknown as Window);
    return tab;
  }

  /** Opens WhatsApp for the student's family; the server answers with the row now reminded. */
  function remind(el: Element, target: ReminderRow, last: LastReminder) {
    openButton(el, target.students[0].id)!.click();
    const request = http.expectOne(url);
    request.flush({ phone: target.whatsAppNumber, text: 'رسالة', row: withReminder(target, last) });
    return request.request;
  }

  it('lists the guardians not reminded yet, siblings together, largest amount first', async () => {
    const { el } = await open();
    expect(text(el, '.tabs a.active')).toBe('التذكيرات');
    expect(shownMonth(el.querySelector('app-month-picker')!)).toBe('2026-12');
    expect(shown(el)).toEqual([7, 9, 11]);
    expect(
      Array.from(el.querySelectorAll('#reminders-filter option')).map((o) => o.textContent!.trim()),
    ).toEqual(['بدون تذكير (3)', 'اتفتح لهم واتساب (1)', 'الكل (4)']);

    const first = row(el, 7);
    expect(text(first, '.guardian')).toBe('محمود علي');
    expect(first.querySelector('a.tel')!.getAttribute('href')).toBe('tel:01012345678');
    expect(text(first, '.students')).toBe('أحمد محمود 600 ج.م سارة محمود مؤرشف 300 ج.م');
    expect(
      Array.from(first.querySelectorAll('.students a')).map((a) => a.getAttribute('href')),
    ).toEqual(['/students/7', '/students/8']);
    expect(text(first, '.remaining')).toBe('900 ج.م');
    expect(openButton(el, 7)!.getAttribute('aria-label')).toBe(
      'فتح واتساب لولي أمر أحمد محمود وسارة محمود',
    );

    // No mobile on file: listed to be called, with nothing to open.
    expect(openButton(el, 9)).toBeNull();
    expect(row(el, 9).querySelector('a.tel')!.getAttribute('href')).toBe('tel:0223456789');
    expect(text(row(el, 9), '.row-actions')).toBe('لا يوجد موبايل لواتساب');

    // What is left to do counts only who can be reached.
    expect(text(el, '.reminders-bar .counts')).toBe('باقي وليا أمر · 1,100 ج.م · بدون موبايل: 1');
  });

  it('filters by who was reminded', async () => {
    const { el, settle } = await open();
    const filter = el.querySelector<HTMLSelectElement>('#reminders-filter')!;
    choose(filter, 'اتفتح لهم واتساب (1)');
    await settle();
    expect(shown(el)).toEqual([10]);
    // The amount in the message is told only when it is not what is owed now.
    expect(text(row(el, 10), '.last')).toBe(
      'اتفتح الواتساب 20/12/2026 16:30 · منى · بمبلغ 400 ج.م',
    );
    expect(undoButton(el, 10)).toBeNull();
    expect(nextButton(el).disabled).toBe(true);

    choose(filter, 'الكل (4)');
    await settle();
    expect(shown(el)).toEqual([7, 9, 10, 11]);
  });

  it('opens the message in WhatsApp and shows the row as reminded, still in its place', async () => {
    const tab = mockTab();
    const { el, settle } = await open();
    openButton(el, 7)!.click();
    expect(window.open).toHaveBeenCalledWith('', '_blank');
    const request = http.expectOne(url);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ studentId: 7, seenReminderId: null });
    await settle();
    // One at a time: the answer decides what the next one sees.
    expect(openButton(el, 7)!.disabled).toBe(true);
    expect(openButton(el, 11)!.disabled).toBe(true);

    request.flush({
      phone: '201012345678',
      text: 'عليهم 900 ج.م',
      row: withReminder(family, reminded(4, { amountPiasters: 90000, undoSeconds: 60 })),
    });
    await settle();
    expect(tab.location.href).toBe(whatsAppLink('201012345678', 'عليهم 900 ج.م'));
    expect(tab.opener).toBeNull();
    expect(shown(el)).toEqual([7, 9, 11]);
    expect(text(row(el, 7), '.last')).toBe('اتفتح الواتساب 20/12/2026 16:30 · منى');
    expect(undoButton(el, 7)).not.toBeNull();
    expect(text(el, '.reminders-bar .counts')).toBe('باقي ولي أمر واحد · 200 ج.م · بدون موبايل: 1');

    // Choosing the filter again starts from what the list says now.
    const filter = el.querySelector<HTMLSelectElement>('#reminders-filter')!;
    choose(filter, 'اتفتح لهم واتساب (2)');
    await settle();
    expect(shown(el)).toEqual([7, 10]);
    choose(filter, 'بدون تذكير (2)');
    await settle();
    expect(shown(el)).toEqual([9, 11]);
  });

  it('reminds again on purpose, telling the server which reminder was seen', async () => {
    mockTab();
    const { el, settle } = await open();
    choose(el.querySelector<HTMLSelectElement>('#reminders-filter')!, 'الكل (4)');
    await settle();
    expect(remind(el, done, reminded(5)).body).toEqual({ studentId: 10, seenReminderId: 3 });
  });

  it('still asks for a family whose reminder named only one of the siblings', async () => {
    mockTab();
    const partly: ReminderRow = {
      ...family,
      students: [{ ...family.students[0], reminded: true }, family.students[1]],
      last: reminded(4, { amountPiasters: 60000 }),
    };
    const { el, settle } = await open([partly, done]);
    expect(shown(el)).toEqual([7]);
    expect(text(row(el, 7), '.last')).toBe(
      'اتفتح الواتساب 20/12/2026 16:30 · منى · بمبلغ 600 ج.م · لم يشمل سارة محمود',
    );
    expect(text(el, '.reminders-bar .counts')).toBe('باقي ولي أمر واحد · 900 ج.م');
    nextButton(el).click();
    await settle();
    expect(document.activeElement).toBe(openButton(el, 7));

    expect(remind(el, partly, reminded(5, { amountPiasters: 90000 })).body).toEqual({
      studentId: 7,
      seenReminderId: 4,
    });
    await settle();
    expect(text(row(el, 7), '.last')).toBe('اتفتح الواتساب 20/12/2026 16:30 · منى');
    expect(text(el, '.reminders-bar .counts')).toBe('تم فتح واتساب للجميع');
  });

  it('goes to the next guardian to remind, past those reached or without a mobile', async () => {
    mockTab();
    const { el, settle } = await open();
    const current = () => el.querySelector('tr.current')?.getAttribute('data-student');

    nextButton(el).click();
    await settle();
    expect(current()).toBe('7');
    expect(document.activeElement).toBe(openButton(el, 7));

    // Again without opening: the one after it, then back to the first.
    nextButton(el).click();
    await settle();
    expect(current()).toBe('11');
    nextButton(el).click();
    await settle();
    expect(current()).toBe('7');

    remind(el, family, reminded(4));
    await settle();
    nextButton(el).click();
    await settle();
    expect(current()).toBe('11');
    remind(el, small, reminded(5));
    await settle();
    expect(nextButton(el).disabled).toBe(true);
    expect(text(el, '.reminders-bar .counts')).toBe('تم فتح واتساب للجميع · بدون موبايل: 1');
  });

  it('takes back a reminder opened by mistake', async () => {
    mockTab();
    const { el, settle } = await open();
    remind(el, family, reminded(4, { undoSeconds: 60 }));
    await settle();

    undoButton(el, 7)!.click();
    const undo = http.expectOne('/api/reminders/4');
    expect(undo.request.method).toBe('DELETE');
    undo.flush(null);
    // The list stays in view while the server is asked what it says now.
    await settle();
    expect(shown(el)).toEqual([7, 9, 11]);
    http.expectOne(url).flush(list(everyone));
    await settle();
    expect(text(row(el, 7), '.last')).toBe('لم يُفتح بعد');
    expect(undoButton(el, 7)).toBeNull();
  });

  it('stops offering the undo when its time is over', async () => {
    mockTab();
    const { el, settle } = await open();
    remind(el, family, reminded(4, { undoSeconds: 0.05 }));
    await settle();
    expect(undoButton(el, 7)).not.toBeNull();
    await new Promise((resolve) => setTimeout(resolve, 100));
    await settle();
    expect(undoButton(el, 7)).toBeNull();
    expect(text(row(el, 7), '.last')).toContain('اتفتح الواتساب');
  });

  it('says why an undo was refused and shows what the server has', async () => {
    const { el, settle } = await open([withReminder(family, reminded(4, { undoSeconds: 30 }))]);
    choose(el.querySelector<HTMLSelectElement>('#reminders-filter')!, 'الكل (1)');
    await settle();
    undoButton(el, 7)!.click();
    http
      .expectOne('/api/reminders/4')
      .flush({ errors: { reminder: ['undo_closed'] } }, { status: 409, statusText: 'Conflict' });
    http.expectOne(url).flush(list([withReminder(family, reminded(4))]));
    await settle();
    expect(text(el, '.reminders-bar [role=alert]')).toContain('انتهت مهلة التراجع');
    expect(undoButton(el, 7)).toBeNull();
  });

  it('opens nothing for a family a colleague has just reminded, and shows who did', async () => {
    const tab = mockTab();
    const { el, settle } = await open();
    openButton(el, 7)!.click();
    http
      .expectOne(url)
      .flush(
        { errors: { reminder: ['already_reminded'] } },
        { status: 409, statusText: 'Conflict' },
      );
    http.expectOne(url).flush(list([withReminder(family, reminded(6)), landline, done, small]));
    await settle();
    expect(tab.close).toHaveBeenCalled();
    expect(tab.location.href).toBe('');
    expect(text(el, '.reminders-bar [role=alert]')).toContain('زميل');
    expect(shown(el)).toEqual([7, 9, 11]);
    expect(text(row(el, 7), '.last')).toContain('منى');
  });

  it('keeps the list when the connection drops', async () => {
    const tab = mockTab();
    const { el, settle } = await open();
    openButton(el, 7)!.click();
    http.expectOne(url).error(new ProgressEvent('error'));
    await settle();
    expect(tab.close).toHaveBeenCalled();
    expect(text(el, '.reminders-bar [role=alert]')).toContain('تعذر الاتصال');
    expect(openButton(el, 7)!.disabled).toBe(false);
  });

  it('asks for another month', async () => {
    const { el, settle } = await open();
    pickMonth(el.querySelector('app-month-picker')!, '2026-11');
    await settle();
    expect(text(el, 'tbody')).toBe('جاري التحميل…');
    http.expectOne('/api/reminders?month=2026-11').flush(list([], '2026-11-01'));
    await settle();
    expect(text(el, 'tbody')).toBe('لا يوجد مبالغ مستحقة حتى نوفمبر 2026.');
    expect(el.querySelector('.reminders-bar')).toBeNull();
  });

  it('says so when everyone was reminded', async () => {
    const { el } = await open([done]);
    expect(text(el, 'tbody')).toBe('لا يوجد أحد في هذا العرض.');
    expect(text(el, '.reminders-bar .counts')).toBe('تم فتح واتساب للجميع');
  });
});

describe('monthly reminders route', () => {
  function find(list: Route[], path: string): Route | undefined {
    for (const route of list) {
      const found = route.path === path ? route : route.children && find(route.children, path);
      if (found) {
        return found;
      }
    }
    return undefined;
  }

  async function allowed(): Promise<boolean> {
    const guards = find(routes, 'reports/reminders')!.canActivate as CanActivateFn[];
    for (const guard of guards) {
      const value = TestBed.runInInjectionContext(() =>
        guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
      );
      const result = isObservable(value)
        ? await firstValueFrom(value as Observable<unknown>)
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

  it('opens for the front desk with billing on', async () => {
    await signInAs('Employee');
    useCentre([Feature.billing]);
    expect(await allowed()).toBe(true);
  });

  it('does not open without billing', async () => {
    await signInAs('Employee');
    useCentre([Feature.attendance]);
    expect(await allowed()).toBe(false);
  });
});
