import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { CentreAlert } from '../core/api/alerts.api';
import { useCentre } from '../testing/centre';
import { AlertBellComponent } from './alert-bell';

@Component({ template: '' })
class EmptyPage {}

const absences: CentreAlert = {
  kind: 'absences',
  version: 'A1',
  count: 5,
  names: ['سارة محمود', 'علي حسن', 'منى سعيد'],
  inARow: 3,
};
const money: CentreAlert = {
  kind: 'money_due',
  version: 'M1',
  count: 2,
  month: '2026-12-01',
  totalPiasters: 45000,
};
const groups: CentreAlert = {
  kind: 'groups',
  version: 'G1',
  count: 2,
  groups: [
    { id: 5, name: 'رياضيات أولى', students: 20, capacity: 20 },
    { id: 6, name: 'فيزياء أولى', students: 18, capacity: 20 },
  ],
};
const limits: CentreAlert = {
  kind: 'limits',
  version: 'L1',
  count: 1,
  limits: [{ key: 'students', name: 'الطلاب', usage: 85, value: 100 }],
};

describe('AlertBellComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: '**', component: EmptyPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    useCentre();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  async function render(alerts: CentreAlert[]) {
    const fixture = TestBed.createComponent(AlertBellComponent);
    fixture.detectChanges();
    http.expectOne('/api/alerts').flush(alerts);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const bell = el.querySelector<HTMLButtonElement>('button.bell')!;
    /** Opens the panel; what the server says then is `now`. */
    const open = async (now: CentreAlert[] = alerts) => {
      bell.click();
      http.expectOne('/api/alerts').flush(now);
      await fixture.whenStable();
      return el.querySelector<HTMLElement>('.alert-panel')!;
    };
    return { fixture, el, bell, open };
  }

  it('counts the alerts on the bell, and says so to a screen reader', async () => {
    const { el, bell } = await render([absences, money]);
    expect(el.querySelector('.bell-count')!.textContent!.trim()).toBe('2');
    expect(bell.getAttribute('aria-label')).toBe('التنبيهات: 2');
    expect(bell.getAttribute('aria-expanded')).toBe('false');
    expect(el.querySelector('.alert-panel')).toBeNull();
  });

  it('shows no count when all is well', async () => {
    const { el, bell, open } = await render([]);
    expect(el.querySelector('.bell-count')).toBeNull();
    expect(bell.getAttribute('aria-label')).toBe('التنبيهات');
    expect((await open()).textContent).toContain('مفيش حاجة محتاجة متابعة دلوقتي');
  });

  it('says what each alert is about and links to the page that deals with it', async () => {
    const { open } = await render([absences, money, groups, limits]);
    const panel = await open();
    const items = Array.from(panel.querySelectorAll('li')).map((li) => ({
      text: li.textContent!.replace(/\s+/g, ' ').trim(),
      href: li.querySelector('a')!.getAttribute('href'),
    }));

    expect(items[0].text).toContain('غياب متتالي: 5 طلاب');
    expect(items[0].text).toContain(
      'غابوا 3 حصص أو أكثر ورا بعض: سارة محمود، علي حسن، منى سعيد و2 غيرهم.',
    );
    expect(items[0].href).toBe('/reports/absences?consecutive=3');

    expect(items[1].text).toContain('لسه باقي من اشتراكات ديسمبر 2026');
    expect(items[1].text).toContain('450 ج.م على طالبين');
    expect(items[1].href).toBe('/reports/overdue');

    expect(items[2].text).toContain('مجموعات اكتملت أو قربت تكتمل: مجموعتان');
    expect(items[2].text).toContain('رياضيات أولى: 20 / 20');
    expect(items[2].text).toContain('فيزياء أولى: 18 / 20');
    expect(items[2].href).toBe('/groups');

    expect(items[3].text).toContain('السنتر قرب من الحد المسموح');
    expect(items[3].text).toContain('الطلاب: 85 / 100');
    expect(items[3].href).toBe('/settings?tab=limits');
  });

  it('opens the group itself when it is only one', async () => {
    const one: CentreAlert = { ...groups, count: 1, groups: [groups.groups[0]] };
    const { open } = await render([one]);
    expect((await open()).querySelector('li a')!.getAttribute('href')).toBe('/groups/5');
  });

  it('asks again on opening', async () => {
    const { el, open } = await render([money]);
    await open([money, limits]);
    expect(el.querySelectorAll('.alert-panel li').length).toBe(2);
    expect(el.querySelector('.bell-count')!.textContent!.trim()).toBe('2');
  });

  it('dismisses an alert the way it was seen', async () => {
    const { fixture, el, open } = await render([money, limits]);
    const panel = await open();
    const button = panel.querySelector<HTMLButtonElement>('li button')!;
    expect(button.getAttribute('aria-label')).toBe('إخفاء: لسه باقي من اشتراكات ديسمبر 2026');
    button.click();
    const request = http.expectOne('/api/alerts/money_due/dismiss');
    expect([request.request.method, request.request.body]).toEqual(['POST', { version: 'M1' }]);
    request.flush([limits]);
    await fixture.whenStable();
    expect(el.querySelectorAll('.alert-panel li').length).toBe(1);
    expect(el.querySelector('.bell-count')!.textContent!.trim()).toBe('1');
  });

  it('says when an alert could not be dismissed, and keeps it', async () => {
    const { fixture, el, open } = await render([money]);
    (await open()).querySelector<HTMLButtonElement>('li button')!.click();
    http.expectOne('/api/alerts/money_due/dismiss').error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect(el.querySelector('.alert-panel [role=alert]')).not.toBeNull();
    expect(el.querySelectorAll('.alert-panel li').length).toBe(1);
  });

  it('closes with Escape, by pressing outside and by going to a page', async () => {
    const { fixture, el, bell, open } = await render([money]);

    await open();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await fixture.whenStable();
    expect(el.querySelector('.alert-panel')).toBeNull();
    expect(document.activeElement === bell || !bell.isConnected).toBe(true);

    await open();
    document.body.click();
    await fixture.whenStable();
    expect(el.querySelector('.alert-panel')).toBeNull();

    const panel = await open();
    panel.querySelector('a')!.click();
    await fixture.whenStable();
    expect(el.querySelector('.alert-panel')).toBeNull();
    expect(TestBed.inject(Router).url).toBe('/reports/overdue');
  });

  it('asks again while moving between pages, at most once a minute', async () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    const { fixture } = await render([money]);
    const router = TestBed.inject(Router);

    await router.navigateByUrl('/students');
    http.expectNone('/api/alerts');

    vi.setSystemTime(Date.now() + 61_000);
    await router.navigateByUrl('/groups');
    // A page change is no place for an error message: the last answer stays.
    http.expectOne('/api/alerts').error(new ProgressEvent('error'));
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).querySelector('.bell-count')).not.toBeNull();
  });
});
