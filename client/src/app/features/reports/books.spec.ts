import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  CanActivateFn,
  RouterStateSnapshot,
  UrlTree,
  provideRouter,
} from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { Observable, firstValueFrom, isObservable } from 'rxjs';
import { routes } from '../../app.routes';
import { Books } from '../../core/api/models';
import { Feature } from '../../core/features';
import { describeAudit, auditActionName, auditAreaNames } from '../../shared/audit';
import { ConfirmService } from '../../shared/confirm';
import { useCentre } from '../../testing/centre';
import { formatDateTime } from '../../shared/format';
import { pickMonth, shownMonth, signInAs } from '../../testing/test-helpers';
import { BooksPage } from './books.page';

const none: Books = {
  closedThrough: null,
  nextToClose: null,
  latestClosable: '2026-11-01',
  closed: [],
};

const two: Books = {
  closedThrough: '2026-10-01',
  nextToClose: '2026-11-01',
  latestClosable: '2026-11-01',
  closed: [
    { month: '2026-10-01', closedAtUtc: '2026-11-02T08:00:00Z', closedByName: 'أحمد المدير' },
    { month: '2026-09-01', closedAtUtc: '2026-10-03T08:00:00Z', closedByName: 'منى السيد' },
  ],
};

describe('closing months', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: 'reports/books', component: BooksPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
    await signInAs('Manager');
  });

  afterEach(() => http.verify());

  async function open(books: Books) {
    const harness = await RouterTestingHarness.create('/reports/books');
    http.expectOne('/api/books').flush(books);
    await harness.fixture.whenStable();
    return harness;
  }

  const text = (el: Element, selector: string) => el.querySelector(selector)?.textContent?.trim();
  const button = (el: Element, label: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent!.trim() === label)!;

  it('closes the first month the manager picks, after asking', async () => {
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    const harness = await open(none);
    const el = harness.routeNativeElement!;
    expect(text(el, '.tabs')).toContain('إقفال الشهور');
    expect(text(el, '.through')).toBe('لم يُقفل أي شهر بعد.');
    const picker = el.querySelector('app-month-picker.first-month')!;
    expect(shownMonth(picker)).toBe('2026-11');
    // November is the latest month that can be closed, so December is off.
    expect(picker.querySelector('select')!.options[10].disabled).toBe(false);
    expect(picker.querySelector('select')!.options[11].disabled).toBe(true);
    expect(el.querySelector('table.closed')).toBeNull();

    pickMonth(picker, '2026-08');
    button(el, 'إقفال الشهر').click();
    await harness.fixture.whenStable();
    expect(ask).toHaveBeenCalledWith('إقفال أغسطس 2026؟', 'إقفال الشهر');
    const request = http.expectOne('/api/books/2026-08/close');
    expect(request.request.method).toBe('POST');
    request.flush({
      ...none,
      closedThrough: '2026-08-01',
      nextToClose: '2026-09-01',
      closed: [two.closed[1]],
    });
    await harness.fixture.whenStable();
    expect(text(el, '.through')).toBe('الشهور مقفولة حتى نهاية أغسطس 2026.');
    expect(button(el, 'إقفال سبتمبر 2026')).toBeTruthy();
  });

  it('does nothing when the manager says no', async () => {
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(false);
    const harness = await open(two);
    button(harness.routeNativeElement!, 'إقفال نوفمبر 2026').click();
    await harness.fixture.whenStable();
    http.expectNone('/api/books/2026-11/close');
  });

  it('lists closed months and closes the next one only', async () => {
    vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    const harness = await open(two);
    const el = harness.routeNativeElement!;
    expect(text(el, '.through')).toBe('الشهور مقفولة حتى نهاية أكتوبر 2026.');
    expect(el.querySelector('app-month-picker.first-month')).toBeNull();
    const rows = Array.from(el.querySelectorAll('table.closed tbody tr')).map((r) =>
      Array.from(r.querySelectorAll('td')).map((td) => td.textContent!.trim()),
    );
    expect(rows).toEqual([
      ['أكتوبر 2026', 'أحمد المدير', formatDateTime('2026-11-02T08:00:00Z')],
      ['سبتمبر 2026', 'منى السيد', formatDateTime('2026-10-03T08:00:00Z')],
    ]);

    button(el, 'إقفال نوفمبر 2026').click();
    await harness.fixture.whenStable();
    http
      .expectOne('/api/books/2026-11/close')
      .flush({ errors: { month: ['not_next'] } }, { status: 409, statusText: 'Conflict' });
    await harness.fixture.whenStable();
    expect(text(el, '.close-error')).toBe(
      'تُقفل الشهور بالترتيب: أقفل الشهر التالي لآخر شهر مقفول.',
    );
  });

  it('says when no month is left to close', async () => {
    const harness = await open({ ...two, nextToClose: null });
    const el = harness.routeNativeElement!;
    expect(text(el, '.none')).toBe('لا يوجد شهر منتهٍ لم يُقفل بعد.');
    expect(el.querySelector('button.close')).toBeNull();
  });

  it('reopens the latest month with a reason', async () => {
    const ask = vi.spyOn(TestBed.inject(ConfirmService), 'ask').mockResolvedValue(true);
    const harness = await open(two);
    const el = harness.routeNativeElement!;
    expect(text(el, 'h3')).toBe('إعادة فتح أكتوبر 2026');

    button(el, 'إعادة فتح الشهر').click();
    await harness.fixture.whenStable();
    expect(text(el, '.reopen-error')).toBe('اكتب سبب إعادة الفتح.');
    expect(ask).not.toHaveBeenCalled();

    const reason = el.querySelector<HTMLInputElement>('#reopen-reason')!;
    reason.value = ' إيصال متأخر ';
    reason.dispatchEvent(new Event('input'));
    button(el, 'إعادة فتح الشهر').click();
    await harness.fixture.whenStable();
    expect(ask).toHaveBeenCalledWith('إعادة فتح أكتوبر 2026؟', 'إعادة فتح الشهر');
    const request = http.expectOne('/api/books/2026-10/reopen');
    expect(request.request.body).toEqual({ reason: 'إيصال متأخر' });
    request.flush({
      ...two,
      closedThrough: '2026-09-01',
      nextToClose: '2026-10-01',
      closed: [two.closed[1]],
    });
    await harness.fixture.whenStable();
    expect(text(el, '.through')).toBe('الشهور مقفولة حتى نهاية سبتمبر 2026.');
    expect(text(el, 'h3')).toBe('إعادة فتح سبتمبر 2026');
    expect(reason.value).toBe('');
  });

  it('names and describes closing in the audit trail', () => {
    expect(auditAreaNames.books).toBe('إقفال الشهور');
    expect(auditActionName('books.month_closed')).toBe('إقفال شهر');
    expect(auditActionName('books.month_reopened')).toBe('إعادة فتح شهر');
    const entry = {
      id: 1,
      createdAtUtc: '2026-12-01T08:00:00Z',
      actorName: 'أحمد المدير',
      byPlatform: false,
      entityType: 'month',
      entityRef: '2026-10',
    };
    expect(describeAudit({ ...entry, action: 'books.month_closed', details: null })).toBe(
      'شهر أكتوبر 2026',
    );
    expect(
      describeAudit({
        ...entry,
        action: 'books.month_reopened',
        details: '{"reason":"إيصال متأخر"}',
      }),
    ).toBe('شهر أكتوبر 2026، السبب: إيصال متأخر');
  });
});

describe('closing months route and tab', () => {
  async function allowed(): Promise<boolean> {
    const route = routes.flatMap((r) => r.children ?? [r]).find((r) => r.path === 'reports/books')!;
    for (const guard of route.canActivate as CanActivateFn[]) {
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

  it('is for managers when billing is on', async () => {
    await signInAs('Manager');
    useCentre([Feature.billing]);
    expect(await allowed()).toBe(true);
  });

  it('is closed to employees', async () => {
    await signInAs('Employee');
    useCentre([Feature.billing]);
    expect(await allowed()).toBe(false);
  });

  it('is closed when billing is off', async () => {
    await signInAs('Manager');
    useCentre([Feature.attendance]);
    expect(await allowed()).toBe(false);
  });
});
