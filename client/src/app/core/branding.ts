/** 1 = sidebar, 2 = top navigation (server enum values). */
export type BrandingLayout = 1 | 2;
/** 1 = comfortable, 2 = compact. */
export type BrandingDensity = 1 | 2;
/** 1 = plain, 2 = colour band, 3 = picture. */
export type LoginStyle = 1 | 2 | 3;

/** The centre's look as the server says it applies now (defaults filled in). */
export interface CentreBranding {
  /** Null for the default colours. */
  primaryColor: string | null;
  primaryText: string | null;
  primaryDark: string | null;
  primaryDarkText: string | null;
  layout: BrandingLayout;
  density: BrandingDensity;
  loginStyle: LoginStyle;
  logoUrl: string | null;
  loginImageUrl: string | null;
  receiptFooter: string | null;
}

export const defaultBranding: CentreBranding = {
  primaryColor: null,
  primaryText: null,
  primaryDark: null,
  primaryDarkText: null,
  layout: 1,
  density: 1,
  loginStyle: 1,
  logoUrl: null,
  loginImageUrl: null,
  receiptFooter: null,
};

/** Default colour of the app, shown in the colour picker when the centre has none. */
export const defaultPrimaryColor = '#1f5fae';

const colourVariables: [keyof CentreBranding, string][] = [
  ['primaryColor', '--brand-accent'],
  ['primaryText', '--brand-accent-text'],
  ['primaryDark', '--brand-accent-dark'],
  ['primaryDarkText', '--brand-accent-dark-text'],
];

/**
 * Applies a centre's look to the page: colour variables (styles.css falls back to the default
 * colours when they are absent), layout and density attributes, and the logo as the tab icon.
 */
export function applyBranding(doc: Document, branding: CentreBranding | null): void {
  const root = doc.documentElement;
  for (const [key, variable] of colourVariables) {
    const value = branding?.[key];
    if (typeof value === 'string' && value) {
      root.style.setProperty(variable, value);
    } else {
      root.style.removeProperty(variable);
    }
  }
  // Hover shade of the centre's colour: the theme's own hover is for the theme's own primary.
  const primary = branding?.primaryColor;
  if (typeof primary === 'string' && /^#[0-9a-f]{6}$/i.test(primary)) {
    root.style.setProperty('--brand-accent-hover', mix(primary, '#000000', 0.15));
  } else {
    root.style.removeProperty('--brand-accent-hover');
  }
  root.dataset['density'] = branding?.density === 2 ? 'compact' : 'comfortable';

  const icon = doc.querySelector<HTMLLinkElement>('link[rel="icon"]');
  if (icon) {
    icon.href = branding?.logoUrl ?? 'favicon.ico';
  }
}

/** WCAG relative luminance of "#rrggbb". */
function luminance(hex: string): number {
  const channel = (i: number) => {
    const c = parseInt(hex.slice(i, i + 2), 16) / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * channel(1) + 0.7152 * channel(3) + 0.0722 * channel(5);
}

export function contrast(a: string, b: string): number {
  const [la, lb] = [luminance(a), luminance(b)];
  return (Math.max(la, lb) + 0.05) / (Math.min(la, lb) + 0.05);
}

/** Text colour for a background, as the server picks it (for the live preview). */
export function textOn(background: string): string {
  return contrast(background, '#ffffff') >= contrast(background, '#111827') ? '#ffffff' : '#111827';
}

/** Whether the colour stands out on the white page (the server's rule: at least 3:1). */
export function isReadable(color: string): boolean {
  return contrast(color, '#ffffff') >= 3;
}

/** The page surface on dark screens (styles.css; BrandingColors.DarkSurface on the server). */
const darkSurface = '#12161b';

/** The colours the server derives from a primary colour, for the live preview. */
export interface BrandingPalette {
  primary: string;
  primaryText: string;
  primaryDark: string;
  primaryDarkText: string;
}

/**
 * The same palette as BrandingColors.Palette on the server: on dark screens the colour is mixed
 * with white, a twentieth at a time, until body text in it reads on the dark surface (4.5:1).
 */
export function paletteOf(primary: string): BrandingPalette {
  let dark = primary;
  for (let step = 1; step <= 20 && contrast(dark, darkSurface) < 4.5; step++) {
    dark = mix(primary, '#ffffff', step / 20);
  }
  return {
    primary,
    primaryText: pickText(primary, '#111827'),
    primaryDark: dark,
    primaryDarkText: pickText(dark, '#0b1220'),
  };
}

function pickText(background: string, darkText: string): string {
  return contrast(background, '#ffffff') >= contrast(background, darkText) ? '#ffffff' : darkText;
}

/** Rounds halves to even, as .NET's Math.Round does, so both sides pick the same colour. */
function roundHalfEven(value: number): number {
  const floor = Math.floor(value);
  const rest = value - floor;
  if (rest !== 0.5) {
    return Math.round(value);
  }
  return floor % 2 === 0 ? floor : floor + 1;
}

function mix(from: string, to: string, amount: number): string {
  const channel = (hex: string, i: number) => parseInt(hex.slice(i, i + 2), 16);
  return (
    '#' +
    [1, 3, 5]
      .map((i) => {
        const x = channel(from, i);
        return roundHalfEven(x + (channel(to, i) - x) * amount)
          .toString(16)
          .padStart(2, '0');
      })
      .join('')
  );
}

/** Words that open many centre names and say nothing about this one. */
const genericWords = new Set(['سنتر', 'مركز', 'أكاديمية', 'اكاديمية', 'مدرسة', 'مجموعة']);

/**
 * The letter that stands for a centre when it has no logo: the first letter of its first
 * distinctive word, without "ال" ("سنتر النور" → "ن").
 */
export function centreInitial(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean);
  const word = words.find((w) => !genericWords.has(w)) ?? words[0] ?? '';
  const bare = word.startsWith('ال') && word.length > 3 ? word.slice(2) : word;
  return (Array.from(bare)[0] ?? '').toUpperCase();
}
