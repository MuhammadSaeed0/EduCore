import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { firstValueFrom } from 'rxjs';
import { routes } from '../../app.routes';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { allFeatures, useCentre } from '../../testing/centre';
import { signInAs } from '../../testing/test-helpers';

/**
 * The real routes: unknown addresses and screens whose feature is off say so in place,
 * keeping the address; every real screen, deep links included, still opens. The screens'
 * own requests are left unanswered: only where the router lands matters here.
 */
describe('unknown and unavailable addresses', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter(routes), provideHttpClient(), provideHttpClientTesting()],
    });
  });

  /** The path of the route the router finally landed on, e.g. "students/:id/statement". */
  function landed(): string | undefined {
    let route: ActivatedRouteSnapshot = TestBed.inject(Router).routerState.snapshot.root;
    while (route.firstChild) {
      route = route.firstChild;
    }
    return route.routeConfig?.path;
  }

  async function open(url: string) {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(url);
    await harness.fixture.whenStable();
    return { harness, el: harness.fixture.nativeElement as HTMLElement };
  }

  it('shows "not found" for an unknown address and keeps it', async () => {
    useCentre();
    await signInAs('Employee');
    const { el } = await open('/no-such-screen');
    expect(TestBed.inject(Location).path()).toBe('/no-such-screen');
    expect(landed()).toBe('**');
    expect(el.querySelector('h1')!.textContent!.trim()).toBe('الصفحة غير موجودة');
    expect(el.querySelector('.not-found a')!.getAttribute('href')).toBe('/');
  });

  it('says a screen is not in the plan, with a way to settings, and keeps the address', async () => {
    useCentre(allFeatures.filter((f) => f !== Feature.billing));
    await signInAs('Manager');
    const { el } = await open('/charges');
    expect(TestBed.inject(Location).path()).toBe('/charges');
    expect(landed()).toBe('unavailable');
    expect(el.querySelector('h1')!.textContent!.trim()).toBe('هذه الميزة غير متاحة في خطتك');
    const links = Array.from(el.querySelectorAll('.not-found a')).map((a) => [
      a.textContent!.trim(),
      a.getAttribute('href'),
    ]);
    expect(links).toEqual([
      ['الإعدادات', '/settings'],
      ['الرئيسية', '/'],
    ]);
  });

  it('tells an employee who can switch the feature on', async () => {
    useCentre(allFeatures.filter((f) => f !== Feature.exams));
    await signInAs('Employee');
    const { el } = await open('/exams');
    expect(TestBed.inject(Location).path()).toBe('/exams');
    expect(el.textContent).toContain('اطلب من مدير السنتر');
    expect(el.querySelector('a[href="/settings"]')).toBeNull();
  });

  it('still opens every real screen, deep links included', async () => {
    useCentre();
    await signInAs('Manager');
    const real: [string, string][] = [
      ['/', ''],
      ['/students', 'students'],
      ['/students/2', 'students/:id'],
      ['/students/2/statement', 'students/:id/statement'],
      ['/students/2/edit', 'students/:id/edit'],
      ['/groups/1', 'groups/:id'],
      ['/groups/1/attendance/2026-12-15', 'groups/:id/attendance/:date'],
      ['/charges', 'charges'],
      ['/payments/new', 'payments/new'],
      ['/reports/daily', 'reports/daily'],
      ['/reports/monthly', 'reports/monthly'],
      ['/payroll', 'payroll'],
      ['/exams/3', 'exams/:id'],
      ['/audit', 'audit'],
      ['/settings', 'settings'],
      ['/password', 'password'],
    ];
    const harness = await RouterTestingHarness.create();
    for (const [url, path] of real) {
      await harness.navigateByUrl(url);
      expect(TestBed.inject(Router).url, url).toBe(url);
      expect(landed(), url).toBe(path);
    }
  });

  it('shows "not found" on the platform site too', async () => {
    await signInAs('PlatformOperator');
    // This host is the platform site, as the server says.
    const lookup = firstValueFrom(TestBed.inject(CentreService).current());
    TestBed.inject(HttpTestingController)
      .expectOne('/api/centre')
      .flush({ code: 'platform_site' }, { status: 404, statusText: 'Not Found' });
    await lookup;
    await open('/no-such-screen');
    expect(TestBed.inject(Location).path()).toBe('/no-such-screen');
    expect(landed()).toBe('**');
  });
});
