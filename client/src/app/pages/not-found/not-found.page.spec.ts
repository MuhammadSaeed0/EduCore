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

  const links = (el: HTMLElement) =>
    Array.from(el.querySelectorAll('.not-found a')).map((a) => [
      a.textContent!.trim(),
      a.getAttribute('href'),
    ]);

  /** Answers the manager's read of the plan, with `key` in the given state. */
  async function answerPlan(
    harness: RouterTestingHarness,
    key: string,
    state: { inPlan: boolean; platformOnly?: boolean },
  ) {
    TestBed.inject(HttpTestingController)
      .expectOne('/api/features')
      .flush({
        planCode: 'basic',
        planName: 'الأساسية',
        features: [
          {
            key,
            tier: 1,
            isAvailable: true,
            inPlan: state.inPlan,
            isEnabled: false,
            platformOnly: state.platformOnly ?? false,
          },
        ],
      });
    await harness.fixture.whenStable();
  }

  it('tells a manager a feature of the plan is only switched off, with a way to settings', async () => {
    useCentre(allFeatures.filter((f) => f !== Feature.auditLog));
    await signInAs('Manager');
    const { harness, el } = await open('/audit');
    expect(TestBed.inject(Location).path()).toBe('/audit');
    expect(landed()).toBe('unavailable');
    await answerPlan(harness, Feature.auditLog, { inPlan: true });
    expect(el.querySelector('h1')!.textContent!.trim()).toBe('ميزة سجل العمليات غير مفعّلة');
    expect(el.textContent).toContain('ضمن خطة السنتر لكنها مقفولة');
    expect(links(el)).toEqual([
      ['الإعدادات', '/settings'],
      ['الرئيسية', '/'],
    ]);
  });

  it('tells a manager when the feature is not in the plan, without a way to settings', async () => {
    useCentre(allFeatures.filter((f) => f !== Feature.billing));
    await signInAs('Manager');
    const { harness, el } = await open('/charges');
    expect(TestBed.inject(Location).path()).toBe('/charges');
    await answerPlan(harness, Feature.billing, { inPlan: false });
    expect(el.querySelector('h1')!.textContent!.trim()).toBe(
      'ميزة الاشتراكات والمدفوعات ليست ضمن خطة السنتر',
    );
    expect(el.textContent).toContain('«الأساسية»');
    expect(el.textContent).toContain('إدارة المنصة');
    expect(links(el)).toEqual([['الرئيسية', '/']]);
  });

  it('sends a manager to the platform for a feature only the platform switches', async () => {
    useCentre(allFeatures.filter((f) => f !== Feature.advancedBranding));
    await signInAs('Manager');
    const { harness, el } = await open('/unavailable?feature=advanced_branding');
    await answerPlan(harness, Feature.advancedBranding, { inPlan: true, platformOnly: true });
    expect(el.textContent).toContain('إدارة المنصة هي التي تشغّل');
    expect(links(el)).toEqual([['الرئيسية', '/']]);
  });

  it('still points a manager to settings when the plan cannot be read', async () => {
    useCentre(allFeatures.filter((f) => f !== Feature.exams));
    await signInAs('Manager');
    const { harness, el } = await open('/exams');
    TestBed.inject(HttpTestingController)
      .expectOne('/api/features')
      .flush(null, { status: 500, statusText: 'Server Error' });
    await harness.fixture.whenStable();
    expect(el.querySelector('h1')!.textContent!.trim()).toBe('ميزة الامتحانات والنتائج غير مفعّلة');
    expect(links(el)).toEqual([
      ['الإعدادات', '/settings'],
      ['الرئيسية', '/'],
    ]);
  });

  it('closes a teacher’s screens, but not their password, when the plan has no teacher accounts', async () => {
    useCentre(allFeatures.filter((f) => f !== Feature.teacherAccounts));
    await signInAs('Teacher');
    const { harness, el } = await open('/groups');
    expect(TestBed.inject(Location).path()).toBe('/groups');
    expect(landed()).toBe('unavailable');
    expect(el.querySelector('h1')!.textContent).toContain('حسابات المدرسين');
    await harness.navigateByUrl('/exams/4');
    expect(landed()).toBe('unavailable');
    await harness.navigateByUrl('/password');
    expect(landed()).toBe('password');
  });

  it('tells an employee who can switch the feature on, without reading the plan', async () => {
    useCentre(allFeatures.filter((f) => f !== Feature.exams));
    await signInAs('Employee');
    const { el } = await open('/exams');
    expect(TestBed.inject(Location).path()).toBe('/exams');
    expect(el.querySelector('h1')!.textContent!.trim()).toBe('ميزة الامتحانات والنتائج غير مفعّلة');
    expect(el.textContent).toContain('اطلب من مدير السنتر');
    expect(el.querySelector('a[href="/settings"]')).toBeNull();
    TestBed.inject(HttpTestingController).expectNone('/api/features');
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
    // It loads the code of every screen, which takes a while on a busy machine.
  }, 20_000);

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
