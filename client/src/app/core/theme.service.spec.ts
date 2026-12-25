import { TestBed } from '@angular/core/testing';
import { ThemeRules, ThemeService, themeStorageKey, themes } from './theme.service';

describe('ThemeService', () => {
  const root = () => document.documentElement;
  const three: ThemeRules = {
    scope: 'alnoor',
    allowed: ['tabler', 'brightleaf', 'shams'],
    default: 'brightleaf',
    switcher: true,
  };

  beforeEach(() => {
    localStorage.clear();
    delete root().dataset['theme'];
    TestBed.resetTestingModule();
  });

  afterEach(() => localStorage.clear());

  it('offers the five looks, and starts on the default one', () => {
    expect(themes.map((t) => t.id)).toEqual(['tabler', 'brightleaf', 'urbix', 'sneat', 'shams']);
    const service = TestBed.inject(ThemeService);
    expect(service.current()).toBe('tabler');
    expect(root().dataset['theme']).toBe('tabler');
    expect(service.topNav()).toBe(false);
    expect(service.canSwitch()).toBe(false);
  });

  it('with the switcher off, applies only the platform’s default whatever was chosen before', () => {
    localStorage.setItem(`${themeStorageKey}.alnoor`, 'shams');
    const service = TestBed.inject(ThemeService);
    service.configure({ ...three, switcher: false });
    expect(service.current()).toBe('brightleaf');
    expect(service.options().map((t) => t.id)).toEqual(['brightleaf']);
    expect(service.canSwitch()).toBe(false);
    service.setTheme('shams');
    expect(service.current()).toBe('brightleaf');
  });

  it('with the switcher on but one design allowed, has nothing to switch', () => {
    const service = TestBed.inject(ThemeService);
    service.configure({ ...three, allowed: ['urbix'], default: 'urbix' });
    expect(service.current()).toBe('urbix');
    expect(service.canSwitch()).toBe(false);
  });

  it('with three designs, switches among them only and remembers the choice per centre', () => {
    const service = TestBed.inject(ThemeService);
    service.configure(three);
    expect(service.current()).toBe('brightleaf');
    expect(service.options().map((t) => t.id)).toEqual(['tabler', 'brightleaf', 'shams']);
    expect(service.canSwitch()).toBe(true);

    service.setTheme('urbix');
    expect(service.current()).toBe('brightleaf');
    service.setTheme('shams');
    expect(root().dataset['theme']).toBe('shams');
    expect(service.topNav()).toBe(true);
    expect(localStorage.getItem(`${themeStorageKey}.alnoor`)).toBe('shams');

    TestBed.resetTestingModule();
    const again = TestBed.inject(ThemeService);
    // The last design shows at once, before the centre loads, to avoid a flash.
    expect(again.current()).toBe('shams');
    again.configure(three);
    expect(again.current()).toBe('shams');
    // Another centre on the same browser keeps its own choice.
    again.configure({ ...three, scope: 'mostakbal' });
    expect(again.current()).toBe('brightleaf');
  });

  it('forgets this browser’s pick for the centre only, so it opens in the centre’s design', () => {
    localStorage.setItem(`${themeStorageKey}.mostakbal`, 'tabler');
    const service = TestBed.inject(ThemeService);
    service.configure(three);
    service.setTheme('shams');

    service.forgetChoice();
    expect(localStorage.getItem(`${themeStorageKey}.alnoor`)).toBeNull();
    expect(localStorage.getItem(`${themeStorageKey}.mostakbal`)).toBe('tabler');
    // A manager saved a new design: the centre reloads and opens in it.
    service.configure({ ...three, default: 'tabler' });
    expect(service.current()).toBe('tabler');
  });

  it('falls back to the default when the stored design is no longer allowed or unknown', () => {
    localStorage.setItem(`${themeStorageKey}.alnoor`, 'sneat');
    const service = TestBed.inject(ThemeService);
    service.configure(three);
    expect(service.current()).toBe('brightleaf');

    localStorage.setItem(`${themeStorageKey}.alnoor`, 'neon');
    service.configure({ ...three, allowed: ['neon', 'tabler'], default: 'neon' });
    expect(service.current()).toBe('tabler');
    expect(service.options().map((t) => t.id)).toEqual(['tabler']);
  });
});
