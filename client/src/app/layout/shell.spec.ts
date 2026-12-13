import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { signInAs } from '../testing/test-helpers';
import { CentreService } from '../core/centre.service';
import { ShellComponent } from './shell';
import { useCentre, usePlatform } from '../testing/centre';

describe('ShellComponent', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: '', component: ShellComponent }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    useCentre();
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  async function navLabels(): Promise<string[]> {
    const harness = await RouterTestingHarness.create('/');
    harness.detectChanges();
    return Array.from(harness.routeNativeElement!.querySelectorAll('nav a')).map((a) =>
      a.textContent!.trim(),
    );
  }

  it('shows the audit trail and settings to managers', async () => {
    await signInAs('Manager');
    expect(await navLabels()).toEqual([
      'الرئيسية',
      'الطلاب',
      'المجموعات',
      'المدرسون',
      'الاشتراكات',
      'المدفوعات',
      'التقارير',
      'سجل العمليات',
      'الإعدادات',
    ]);
  });

  it('hides settings from employees', async () => {
    await signInAs('Employee');
    expect(await navLabels()).toEqual([
      'الرئيسية',
      'الطلاب',
      'المجموعات',
      'المدرسون',
      'الاشتراكات',
      'المدفوعات',
      'التقارير',
    ]);
  });

  it('hides billing pages and reports when billing is off', async () => {
    useCentre(['attendance']);
    await signInAs('Manager');
    expect(await navLabels()).toEqual([
      'الرئيسية',
      'الطلاب',
      'المجموعات',
      'المدرسون',
      'سجل العمليات',
      'الإعدادات',
    ]);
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
    ]);
    expect(el.querySelector('.brand')!.textContent).toContain('إدارة المنصة');
  });

  it('links every user to changing their password', async () => {
    await signInAs('Employee');
    const harness = await RouterTestingHarness.create('/');
    harness.detectChanges();
    const link = Array.from(harness.routeNativeElement!.querySelectorAll('header a')).find(
      (a) => a.textContent!.trim() === 'تغيير كلمة المرور',
    )!;
    expect(link.getAttribute('href')).toBe('/password');
  });
});
