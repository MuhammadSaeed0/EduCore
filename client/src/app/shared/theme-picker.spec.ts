import { TestBed } from '@angular/core/testing';
import { ThemeService, themeStorageKey } from '../core/theme.service';
import { ThemePickerComponent } from './theme-picker';

describe('ThemePickerComponent', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.inject(ThemeService).configure({
      scope: 'alnoor',
      allowed: ['tabler', 'brightleaf', 'shams'],
      default: 'tabler',
      switcher: true,
    });
  });
  afterEach(() => localStorage.clear());

  it('draws only the allowed looks in their own colours and marks the one in use', async () => {
    const fixture = TestBed.createComponent(ThemePickerComponent);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const options = Array.from(el.querySelectorAll<HTMLButtonElement>('button.theme-option'));
    expect(options.map((b) => b.querySelector('.theme-name')!.textContent!.trim())).toEqual([
      'منظم',
      'ورقة خضراء',
      'شمس',
    ]);
    expect(
      options.map((b) => b.querySelector<HTMLElement>('.theme-preview')!.dataset['theme']),
    ).toEqual(['tabler', 'brightleaf', 'shams']);
    expect(options.map((b) => b.getAttribute('aria-pressed'))).toEqual(['true', 'false', 'false']);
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
    expect(localStorage.getItem(`${themeStorageKey}.alnoor`)).toBe('brightleaf');
    const pressed = el.querySelector('button[aria-pressed="true"] .theme-name')!;
    expect(pressed.textContent!.trim()).toBe('ورقة خضراء');
  });
});
