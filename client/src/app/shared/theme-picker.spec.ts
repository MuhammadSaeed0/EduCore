import { TestBed } from '@angular/core/testing';
import { ThemeService, themeStorageKey } from '../core/theme.service';
import { ThemePickerComponent } from './theme-picker';

describe('ThemePickerComponent', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());

  it('draws each look in its own colours and marks the one in use', async () => {
    const fixture = TestBed.createComponent(ThemePickerComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const options = Array.from(el.querySelectorAll<HTMLButtonElement>('button.theme-option'));
    expect(options.map((b) => b.querySelector('.theme-name')!.textContent!.trim())).toEqual([
      'منظم',
      'ورقة خضراء',
      'مربعات ملونة',
      'ناعم',
      'شمس',
    ]);
    expect(
      options.map((b) => b.querySelector<HTMLElement>('.theme-preview')!.dataset['theme']),
    ).toEqual(['tabler', 'brightleaf', 'urbix', 'sneat', 'shams']);
    expect(options.map((b) => b.getAttribute('aria-pressed'))).toEqual([
      'true',
      'false',
      'false',
      'false',
      'false',
    ]);
    expect(el.querySelector('h2')!.textContent).toBe('التصميم');
  });

  it('switches the look on click', async () => {
    const fixture = TestBed.createComponent(ThemePickerComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    el.querySelectorAll<HTMLButtonElement>('button.theme-option')[1].click();
    await fixture.whenStable();
    expect(TestBed.inject(ThemeService).current()).toBe('brightleaf');
    expect(document.documentElement.dataset['theme']).toBe('brightleaf');
    expect(localStorage.getItem(themeStorageKey)).toBe('brightleaf');
    const pressed = el.querySelector('button[aria-pressed="true"] .theme-name')!;
    expect(pressed.textContent!.trim()).toBe('ورقة خضراء');
  });
});
