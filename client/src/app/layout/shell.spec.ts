import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { signInAs } from '../testing/test-helpers';
import { CentreService } from '../core/centre.service';
import { ShellComponent } from './shell';
import { useCentre, usePlatform } from '../testing/centre';
import { ThemeService } from '../core/theme.service';
import { AuthService } from '../core/auth.service';

describe('ShellComponent', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: '', component: ShellComponent },
          { path: '**', component: ShellComponent },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    useCentre();
  });

  afterEach(() => {
    // The bell asks for its alerts; it has its own spec.
    TestBed.inject(HttpTestingController).match('/api/alerts');
    TestBed.inject(HttpTestingController).verify();
  });

  async function navLabels(): Promise<string[]> {
    const harness = await RouterTestingHarness.create('/');
    harness.detectChanges();
    return Array.from(harness.routeNativeElement!.querySelectorAll('nav a')).map((a) =>
      a.textContent!.trim(),
    );
  }

  async function render() {
    const harness = await RouterTestingHarness.create('/');
    harness.detectChanges();
    return harness.fixture.nativeElement as HTMLElement;
  }

  it('shows the centre’s logo and its chosen top menu', async () => {
    useCentre(undefined, { logoUrl: '/api/centre/logo?v=2', layout: 2 });
    await signInAs('Employee');
    const el = await render();
    expect(el.querySelector('.brand img.logo')!.getAttribute('src')).toBe('/api/centre/logo?v=2');
    expect(el.querySelector('.layout')!.classList).toContain('topnav');
  });

  it('keeps the side menu and no logo by default', async () => {
    await signInAs('Employee');
    const el = await render();
    expect(el.querySelector('img.logo')).toBeNull();
    expect(el.querySelector('.brand-mark')!.textContent).toBe('ن');
    expect(el.querySelector('.layout')!.classList).not.toContain('topnav');
  });

  it('lays the menu across the top in the Shams look', async () => {
    TestBed.inject(ThemeService).configure({
      scope: 'alnoor',
      allowed: ['shams'],
      default: 'shams',
      switcher: false,
    });
    await signInAs('Employee');
    const el = await render();
    expect(el.querySelector('.layout')!.classList).toContain('topnav');
    localStorage.clear();
  });

  it('keeps the side menu on the platform site whatever the look', async () => {
    TestBed.inject(ThemeService).configure({
      scope: 'alnoor',
      allowed: ['shams'],
      default: 'shams',
      switcher: false,
    });
    usePlatform();
    await signInAs('Manager');
    const el = await render();
    expect(el.querySelector('.layout')!.classList).not.toContain('topnav');
    localStorage.clear();
  });

  it('never applies a centre’s look on the platform site', async () => {
    useCentre(undefined, { logoUrl: '/api/centre/logo?v=2', layout: 2 });
    usePlatform();
    await signInAs('Manager');
    const el = await render();
    expect(el.querySelector('img.logo')).toBeNull();
    expect(el.querySelector('.brand-mark')).toBeNull();
    expect(el.querySelector('.layout')!.classList).not.toContain('topnav');
  });

  it('shows the audit trail and settings to managers', async () => {
    await signInAs('Manager');
    expect(await navLabels()).toEqual([
      'الرئيسية',
      'الطلاب',
      'المجموعات',
      'الحضور بالكارت',
      'الجدول الأسبوعي',
      'المدرسون',
      'الاشتراكات',
      'المدفوعات',
      'التقارير',
      'الامتحانات',
      'مرتبات المدرسين',
      'المصروفات',
      'الحسابات',
      'سجل العمليات',
      'الإعدادات',
    ]);
  });

  it('keeps four pages in the phone bar and puts the rest behind «المزيد»', async () => {
    await signInAs('Manager');
    const el = await render();
    const items = Array.from(el.querySelectorAll('nav li'));
    expect(items.filter((li) => !li.classList.contains('extra')).length).toBe(5);
    expect(items.filter((li) => li.classList.contains('extra')).length).toBe(11);

    const more = el.querySelector<HTMLButtonElement>('nav .more-toggle')!;
    expect(more.textContent!.trim()).toBe('المزيد');
    expect(more.getAttribute('aria-expanded')).toBe('false');
    more.click();
    TestBed.inject(ApplicationRef).tick();
    expect(more.getAttribute('aria-expanded')).toBe('true');
    expect(el.querySelector('nav')!.classList).toContain('more-open');

    // Picking a page closes the menu.
    el.querySelector<HTMLAnchorElement>('nav li.extra a')!.click();
    TestBed.inject(ApplicationRef).tick();
    expect(el.querySelector('nav')!.classList).not.toContain('more-open');
  });

  it('shows no «المزيد» when every page fits in the bar', async () => {
    TestBed.inject(CentreService).centre.set(null);
    usePlatform();
    await signInAs('Manager');
    const el = await render();
    expect(el.querySelector('nav .more-toggle')).toBeNull();
    expect(el.querySelector('nav li.extra')).toBeNull();
  });

  it('hides settings from employees', async () => {
    await signInAs('Employee');
    expect(await navLabels()).toEqual([
      'الرئيسية',
      'الطلاب',
      'المجموعات',
      'الحضور بالكارت',
      'الجدول الأسبوعي',
      'المدرسون',
      'الاشتراكات',
      'المدفوعات',
      'التقارير',
      'الامتحانات',
    ]);
  });

  it('shows an employee the pages their permissions open, and follows a change', async () => {
    await signInAs('Employee', ['expenses', 'audit_log']);
    const harness = await RouterTestingHarness.create('/');
    harness.detectChanges();
    const labels = () =>
      Array.from(harness.routeNativeElement!.querySelectorAll('nav a')).map((a) =>
        a.textContent!.trim(),
      );
    // Expenses and the audit log are given; attendance by card is not; payroll, accounts and
    // settings stay with managers.
    expect(labels()).toEqual([
      'الرئيسية',
      'الطلاب',
      'المجموعات',
      'الجدول الأسبوعي',
      'المدرسون',
      'الاشتراكات',
      'المدفوعات',
      'التقارير',
      'الامتحانات',
      'المصروفات',
      'سجل العمليات',
    ]);

    // A manager takes the audit log away; the server refuses, the session is read again.
    const auth = TestBed.inject(AuthService);
    auth.refresh();
    TestBed.inject(HttpTestingController)
      .expectOne('/api/auth/session')
      .flush({
        authenticated: true,
        user: { ...auth.user()!, permissions: ['expenses', 'attendance'] },
      });
    harness.detectChanges();
    expect(labels()).toContain('الحضور بالكارت');
    expect(labels()).toContain('المصروفات');
    expect(labels()).not.toContain('سجل العمليات');
  });

  it('hides billing pages when billing is off, keeping reports for the absence report', async () => {
    useCentre(['attendance', 'audit_log']);
    await signInAs('Manager');
    expect(await navLabels()).toEqual([
      'الرئيسية',
      'الطلاب',
      'المجموعات',
      'الحضور بالكارت',
      'الجدول الأسبوعي',
      'المدرسون',
      'التقارير',
      'الحسابات',
      'سجل العمليات',
      'الإعدادات',
    ]);
  });

  it('hides reports when neither billing nor attendance is on', async () => {
    useCentre(['audit_log']);
    await signInAs('Manager');
    expect(await navLabels()).not.toContain('التقارير');
  });

  it('hides the audit trail when the centre switches it off', async () => {
    useCentre(['attendance']);
    await signInAs('Manager');
    const labels = await navLabels();
    expect(labels).not.toContain('سجل العمليات');
    expect(labels).toContain('الإعدادات');
  });

  it('shows only platform pages on the platform site', async () => {
    TestBed.inject(CentreService).centre.set(null);
    usePlatform();
    await signInAs('Manager');
    const harness = await RouterTestingHarness.create('/');
    harness.detectChanges();
    const el = harness.routeNativeElement!;
    expect(Array.from(el.querySelectorAll('nav a')).map((a) => a.textContent!.trim())).toEqual([
      'السناتر',
      'اشتراكات السناتر',
    ]);
    expect(el.querySelector('.brand')!.textContent).toContain('إدارة المنصة');
  });

  it('puts each menu item’s icon beside its label, and the user under the menu', async () => {
    await signInAs('Employee');
    const el = await render();
    const first = el.querySelector('nav a')!;
    expect(first.querySelector('app-icon svg')).not.toBeNull();
    expect(first.textContent!.trim()).toBe('الرئيسية');
    expect(el.querySelector('.sidebar .account .who')).not.toBeNull();
    expect(el.querySelector('.brand small')!.textContent).toBe('نظام إدارة السنتر');
  });

  it('links the platform owner to the platform accounts and settings', async () => {
    TestBed.inject(CentreService).centre.set(null);
    usePlatform();
    await signInAs('PlatformSuperAdmin');
    const el = await render();
    const links = Array.from(el.querySelectorAll('nav a'));
    const href = (label: string) =>
      links.find((a) => a.textContent!.trim() === label)!.getAttribute('href');
    expect(href('حسابات المنصة')).toBe('/accounts');
    expect(href('النسخة الأوفلاين')).toBe('/offline');
    expect(href('إعدادات المنصة')).toBe('/platform-settings');
    expect(el.querySelector('.nav-disabled')).toBeNull();
    expect(el.querySelector('.who small')!.textContent!.trim()).toBe('مالك المنصة');
  });

  it('gives a full-access account the same pages, named by its level', async () => {
    TestBed.inject(CentreService).centre.set(null);
    usePlatform();
    await signInAs('PlatformFull');
    const el = await render();
    expect(Array.from(el.querySelectorAll('nav a')).map((a) => a.textContent!.trim())).toEqual([
      'السناتر',
      'اشتراكات السناتر',
      'حسابات المنصة',
      'النسخة الأوفلاين',
      'إعدادات المنصة',
    ]);
    expect(el.querySelector('.who small')!.textContent!.trim()).toBe('صلاحية كاملة');
  });

  it('shows operators the accounts and settings disabled, with the reason', async () => {
    TestBed.inject(CentreService).centre.set(null);
    usePlatform();
    await signInAs('PlatformOperator');
    const el = await render();
    expect(Array.from(el.querySelectorAll('nav a')).map((a) => a.textContent!.trim())).toEqual([
      'السناتر',
      'اشتراكات السناتر',
    ]);
    const disabled = Array.from(el.querySelectorAll('.nav-disabled'));
    expect(disabled.map((d) => d.getAttribute('aria-disabled'))).toEqual(['true', 'true', 'true']);
    expect(disabled[0].textContent).toContain('حسابات المنصة');
    expect(disabled[1].textContent).toContain('النسخة الأوفلاين');
    expect(disabled[2].textContent).toContain('إعدادات المنصة');
    for (const item of disabled) {
      expect(item.textContent).toContain('تحتاج صلاحية كاملة');
    }
    expect(el.querySelector('.who small')!.textContent!.trim()).toBe('إدارة السناتر');
  });

  it('lets a view-only account open the centre pages and names it as view-only', async () => {
    TestBed.inject(CentreService).centre.set(null);
    usePlatform();
    await signInAs('PlatformViewer');
    const el = await render();
    expect(Array.from(el.querySelectorAll('nav a')).map((a) => a.textContent!.trim())).toEqual([
      'السناتر',
      'اشتراكات السناتر',
    ]);
    expect(el.querySelectorAll('.nav-disabled').length).toBe(3);
    expect(el.querySelector('.who small')!.textContent!.trim()).toBe('مشاهدة فقط');
  });

  it('never shows the platform settings on a centre site', async () => {
    await signInAs('Manager');
    const el = await render();
    expect(el.textContent).not.toContain('إعدادات المنصة');
  });

  it('has a bell for the centre’s staff only', async () => {
    await signInAs('Employee');
    expect((await render()).querySelector('app-alert-bell')).not.toBeNull();
  });

  it('has no bell when the centre’s plan has no alerts', async () => {
    useCentre(['billing']);
    await signInAs('Manager');
    expect((await render()).querySelector('app-alert-bell')).toBeNull();
  });

  it('gives a teacher no pages when the plan has no teacher accounts', async () => {
    useCentre(['attendance']);
    await signInAs('Teacher');
    expect(await navLabels()).toEqual([]);
  });

  it.each(['Teacher', 'PlatformFull'] as const)('has no bell for %s', async (role) => {
    if (role === 'PlatformFull') {
      usePlatform();
    }
    await signInAs(role);
    expect((await render()).querySelector('app-alert-bell')).toBeNull();
  });

  it('links every user to changing their password', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/');
    harness.detectChanges();
    const link = Array.from(harness.routeNativeElement!.querySelectorAll('.account a')).find(
      (a) => a.textContent!.trim() === 'تغيير كلمة المرور',
    )!;
    expect(link.getAttribute('href')).toBe('/password');
  });
});
