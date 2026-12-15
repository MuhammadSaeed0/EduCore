import { TestBed } from '@angular/core/testing';
import { ThemeService, themeStorageKey, themes } from './theme.service';

describe('ThemeService', () => {
  const root = () => document.documentElement;

  beforeEach(() => {
    localStorage.clear();
    delete root().dataset['theme'];
    TestBed.resetTestingModule();
  });

  afterEach(() => {
    localStorage.clear();
    window.history.replaceState(null, '', '/');
  });

  it('offers the five looks, and starts on the default one', () => {
    expect(themes.map((t) => t.id)).toEqual(['tabler', 'brightleaf', 'urbix', 'sneat', 'shams']);
    const service = TestBed.inject(ThemeService);
    expect(service.current()).toBe('tabler');
    expect(root().dataset['theme']).toBe('tabler');
    expect(service.topNav()).toBe(false);
  });

  it('switches at once and remembers the choice', () => {
    const service = TestBed.inject(ThemeService);
    service.setTheme('shams');
    expect(root().dataset['theme']).toBe('shams');
    expect(service.topNav()).toBe(true);
    expect(localStorage.getItem(themeStorageKey)).toBe('shams');

    TestBed.resetTestingModule();
    expect(TestBed.inject(ThemeService).current()).toBe('shams');
  });

  it('takes ?theme= when nothing is stored, and ignores names it does not know', () => {
    window.history.replaceState(null, '', '/?theme=urbix');
    expect(TestBed.inject(ThemeService).current()).toBe('urbix');

    TestBed.resetTestingModule();
    localStorage.setItem(themeStorageKey, 'neon');
    window.history.replaceState(null, '', '/?theme=nothing');
    expect(TestBed.inject(ThemeService).current()).toBe('tabler');
  });

  it('prefers the stored choice to the address', () => {
    localStorage.setItem(themeStorageKey, 'sneat');
    window.history.replaceState(null, '', '/?theme=urbix');
    expect(TestBed.inject(ThemeService).current()).toBe('sneat');
  });
});
