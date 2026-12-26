import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { useCentre } from '../../testing/centre';
import { SettingsPage } from './settings.page';

describe('SettingsPage', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([{ path: '', component: SettingsPage }]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    useCentre();
  });

  it('shows one section at a time, starting with the features', async () => {
    const fixture = TestBed.createComponent(SettingsPage);
    fixture.detectChanges();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const tabs = Array.from(el.querySelectorAll<HTMLButtonElement>('[role=tab]'));
    expect(tabs.map((t) => t.textContent!.trim())).toEqual([
      'الميزات',
      'شكل السنتر',
      'الصفوف والمواد',
      'رسالة واتساب',
      'خصم الإخوة',
      'التنبيهات',
      'الحدود والاستخدام',
      'نسخة من البيانات',
    ]);
    expect(tabs[0].getAttribute('aria-selected')).toBe('true');
    expect(el.querySelector('app-features-editor')).not.toBeNull();
    expect(el.querySelector('app-branding-editor')).toBeNull();

    tabs[1].click();
    await fixture.whenStable();
    expect(tabs[1].getAttribute('aria-selected')).toBe('true');
    expect(el.querySelector('app-features-editor')).toBeNull();
    expect(el.querySelector('app-branding-editor')).not.toBeNull();

    tabs[2].click();
    await fixture.whenStable();
    expect(el.querySelectorAll('app-catalog-editor').length).toBe(2);

    tabs[3].click();
    await fixture.whenStable();
    expect(el.querySelector('app-reminder-template-editor')).not.toBeNull();

    tabs[4].click();
    await fixture.whenStable();
    expect(el.querySelector('app-sibling-discount-editor')).not.toBeNull();

    tabs[5].click();
    await fixture.whenStable();
    expect(el.querySelector('app-alert-settings-editor')).not.toBeNull();

    // The centre's limits, read-only: only the platform sets them.
    tabs[6].click();
    await fixture.whenStable();
    expect(el.querySelector('app-limits-editor')).not.toBeNull();
    expect(el.querySelector('app-limits-editor input')).toBeNull();

    tabs[7].click();
    await fixture.whenStable();
    expect(el.querySelector('app-data-export')).not.toBeNull();
    TestBed.inject(HttpTestingController).match(() => true);
  });

  it('has no WhatsApp message or siblings discount tab when billing is off', async () => {
    useCentre(['attendance']);
    const fixture = TestBed.createComponent(SettingsPage);
    fixture.detectChanges();
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const labels = Array.from(el.querySelectorAll('[role=tab]')).map((t) => t.textContent!.trim());
    expect(labels).not.toContain('رسالة واتساب');
    expect(labels).not.toContain('خصم الإخوة');
    TestBed.inject(HttpTestingController).match(() => true);
  });

  it('follows a link to another section while it is open', async () => {
    const harness = await RouterTestingHarness.create('/');
    harness.detectChanges();
    const el = harness.routeNativeElement!;
    expect(el.querySelector('#tab-features')!.getAttribute('aria-selected')).toBe('true');
    await harness.navigateByUrl('/?tab=limits');
    expect(el.querySelector('#tab-limits')!.getAttribute('aria-selected')).toBe('true');
    TestBed.inject(HttpTestingController).match(() => true);
  });

  it('opens the section named in the address, and ignores a hidden one', async () => {
    await TestBed.inject(Router).navigateByUrl('/?tab=catalog');
    let fixture = TestBed.createComponent(SettingsPage);
    fixture.detectChanges();
    await fixture.whenStable();
    let el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('#tab-catalog')!.getAttribute('aria-selected')).toBe('true');
    expect(el.querySelectorAll('app-catalog-editor').length).toBe(2);

    useCentre(['attendance']);
    await TestBed.inject(Router).navigateByUrl('/?tab=reminders');
    fixture = TestBed.createComponent(SettingsPage);
    fixture.detectChanges();
    await fixture.whenStable();
    el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('#tab-features')!.getAttribute('aria-selected')).toBe('true');
    TestBed.inject(HttpTestingController).match(() => true);
  });

  it('has no alerts tab when the plan has no alerts', async () => {
    useCentre(['attendance', 'billing']);
    const fixture = TestBed.createComponent(SettingsPage);
    fixture.detectChanges();
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).querySelector('#tab-alerts')).toBeNull();
    TestBed.inject(HttpTestingController).match(() => true);
  });
});
