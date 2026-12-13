import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { signInAs } from '../testing/test-helpers';
import { ShellComponent } from './shell';
import { useCentre } from '../testing/centre';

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

  it('shows settings to managers', async () => {
    await signInAs('Manager');
    expect(await navLabels()).toEqual([
      'الرئيسية',
      'الطلاب',
      'المجموعات',
      'المدرسون',
      'الاشتراكات',
      'المدفوعات',
      'التقارير',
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
    expect(await navLabels()).toEqual(['الرئيسية', 'الطلاب', 'المجموعات', 'المدرسون', 'الإعدادات']);
  });
});
