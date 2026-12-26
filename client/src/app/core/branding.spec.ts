import {
  applyBranding,
  centreInitial,
  contrast,
  defaultBranding,
  defaultPrimaryColor,
  isReadable,
  paletteOf,
  textOn,
} from './branding';

describe('applyBranding', () => {
  let icon: HTMLLinkElement;

  beforeEach(() => {
    icon = document.createElement('link');
    icon.rel = 'icon';
    icon.href = 'favicon.ico';
    document.head.appendChild(icon);
  });

  afterEach(() => {
    icon.remove();
    applyBranding(document, null);
  });

  const root = () => document.documentElement;

  it('sets the colour variables, compact density and the logo as the tab icon', () => {
    applyBranding(document, {
      ...defaultBranding,
      primaryColor: '#7a1f5c',
      primaryText: '#ffffff',
      primaryDark: '#d68fbf',
      primaryDarkText: '#111827',
      density: 2,
      logoUrl: '/api/centre/logo?v=4',
    });
    expect(root().style.getPropertyValue('--brand-accent')).toBe('#7a1f5c');
    expect(root().style.getPropertyValue('--brand-accent-text')).toBe('#ffffff');
    expect(root().style.getPropertyValue('--brand-accent-dark')).toBe('#d68fbf');
    expect(root().style.getPropertyValue('--brand-accent-dark-text')).toBe('#111827');
    expect(root().style.getPropertyValue('--brand-accent-hover')).toBe('#681a4e');
    expect(root().dataset['density']).toBe('compact');
    expect(icon.getAttribute('href')).toBe('/api/centre/logo?v=4');
  });

  it('goes back to the default look when the centre has none', () => {
    applyBranding(document, { ...defaultBranding, primaryColor: '#7a1f5c', density: 2 });
    applyBranding(document, defaultBranding);
    expect(root().style.getPropertyValue('--brand-accent')).toBe('');
    expect(root().style.getPropertyValue('--brand-accent-hover')).toBe('');
    expect(root().dataset['density']).toBe('comfortable');
    expect(icon.getAttribute('href')).toBe('favicon.ico');

    applyBranding(document, { ...defaultBranding, primaryColor: '#7a1f5c' });
    applyBranding(document, null);
    expect(root().style.getPropertyValue('--brand-accent')).toBe('');
  });
});

describe('colour checks', () => {
  it('measures contrast as WCAG does', () => {
    expect(contrast('#000000', '#ffffff')).toBeCloseTo(21, 5);
    expect(contrast('#ffffff', '#ffffff')).toBeCloseTo(1, 5);
  });

  it('accepts colours that stand out on white, as the server does', () => {
    expect(isReadable('#1f5fae')).toBe(true);
    expect(isReadable('#767676')).toBe(true);
    expect(isReadable('#ffff00')).toBe(false);
  });

  it('picks white text on dark colours and dark text on light ones', () => {
    expect(textOn('#1f5fae')).toBe('#ffffff');
    expect(textOn('#ffd54f')).toBe('#111827');
  });
});

describe('paletteOf', () => {
  // The same colours as BrandingColorsTests.The_palette_matches_the_client_preview on the server.
  it.each([
    ['#1f5fae', '#ffffff', '#5787c2', '#0b1220'],
    ['#7a1f5c', '#ffffff', '#a96d95', '#0b1220'],
    ['#0a0a2c', '#ffffff', '#848496', '#0b1220'],
    ['#14532d', '#ffffff', '#668f76', '#0b1220'],
    ['#ffd54f', '#111827', '#ffd54f', '#0b1220'],
  ])('derives %s as the server does', (primary, primaryText, primaryDark, primaryDarkText) => {
    expect(paletteOf(primary)).toEqual({ primary, primaryText, primaryDark, primaryDarkText });
  });
});

describe('centreInitial', () => {
  it.each([
    ['سنتر النور (تجريبي)', 'ن'],
    ['مركز المستقبل', 'م'],
    ['أكاديمية الفاروق', 'ف'],
    ['سنتر', 'س'],
    ['bright minds', 'B'],
    ['  ', ''],
  ])('%s → %s', (name, initial) => {
    expect(centreInitial(name)).toBe(initial);
  });
});

describe('applyBranding', () => {
  it('colours the installed app’s title bar like the site', () => {
    const doc = document.implementation.createHTMLDocument();
    doc.head.innerHTML = '<meta name="theme-color" content="#000000">';
    const colour = () => doc.querySelector<HTMLMetaElement>('meta[name="theme-color"]')!.content;
    applyBranding(doc, { ...defaultBranding, primaryColor: '#0e7c66' });
    expect(colour()).toBe('#0e7c66');
    applyBranding(doc, null);
    expect(colour()).toBe(defaultPrimaryColor);
  });
});
