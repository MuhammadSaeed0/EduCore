/** 1 = sidebar, 2 = top navigation (server enum values). */
export type BrandingLayout = 1 | 2;
/** 1 = comfortable, 2 = compact. */
export type BrandingDensity = 1 | 2;
/** 1 = plain, 2 = colour band, 3 = picture. */
export type LoginStyle = 1 | 2 | 3;

/** 1 = IBM Plex Sans Arabic, 2 = the device's own font. */
export type BrandingFont = 1 | 2;
/** 1 = none, 2 = soft, 3 = medium. */
export type BrandingShadow = 1 | 2 | 3;

/** Fine tuning on top of the design; null leaves the design's own value. */
export interface BrandingTokens {
  primaryHoverColor: string | null;
  accentColor: string | null;
  textColor: string | null;
  mutedTextColor: string | null;
  pageColor: string | null;
  cardColor: string | null;
  borderColor: string | null;
  font: BrandingFont | null;
  /** CSS pixels, 13–18. */
  fontSize: number | null;
  /** Hundredths, 130–190. */
  lineHeight: number | null;
  /** CSS pixels, 0–16. */
  radius: number | null;
  shadow: BrandingShadow | null;
}

export const emptyTokens: BrandingTokens = {
  primaryHoverColor: null,
  accentColor: null,
  textColor: null,
  mutedTextColor: null,
  pageColor: null,
  cardColor: null,
  borderColor: null,
  font: null,
  fontSize: null,
  lineHeight: null,
  radius: null,
  shadow: null,
};

/** The designs the centre may use, in order, and the one it opens in. */
export interface ThemeChoice {
  allowed: string[];
  default: string;
}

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
  tokens: BrandingTokens;
  themes: ThemeChoice;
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
  tokens: emptyTokens,
  themes: { allowed: ['tabler'], default: 'tabler' },
};

export const fontStacks: Record<BrandingFont, string> = {
  1: "'IBM Plex Sans Arabic', 'Segoe UI', Tahoma, system-ui, sans-serif",
  2: "'Segoe UI', Tahoma, system-ui, sans-serif",
};

const shadows: Record<BrandingShadow, [string, string]> = {
  1: ['none', 'none'],
  2: ['0 1px 2px rgb(16 24 32 / 0.05)', '0 4px 12px rgb(16 24 32 / 0.07)'],
  3: ['0 2px 6px rgb(16 24 32 / 0.1)', '0 10px 24px -8px rgb(16 24 32 / 0.18)'],
};

/**
 * The design tokens a centre's fine tuning replaces, as CSS custom properties. Used on <html>
 * for the whole app and on the editor's live preview. Text colours come as a set, and with them
 * the hover and selected backgrounds are recomputed from the new card so their text stays readable.
 */
export function tokenVariables(
  tokens: BrandingTokens,
  primaryColor: string | null,
): Record<string, string> {
  const vars: Record<string, string> = {};
  if (primaryColor) {
    vars['--brand-accent'] = primaryColor;
    vars['--brand-accent-text'] = textOn(primaryColor);
    vars['--brand-accent-hover'] = tokens.primaryHoverColor ?? mix(primaryColor, '#000000', 0.15);
  }
  if (tokens.accentColor) {
    vars['--brand-highlight'] = tokens.accentColor;
  }
  if (
    tokens.textColor &&
    tokens.mutedTextColor &&
    tokens.pageColor &&
    tokens.cardColor &&
    tokens.borderColor
  ) {
    vars['--text'] = tokens.textColor;
    vars['--text-muted'] = tokens.mutedTextColor;
    vars['--surface-sunken'] = tokens.pageColor;
    vars['--surface-raised'] = tokens.cardColor;
    vars['--border'] = tokens.borderColor;
    vars['--border-strong'] = mix(tokens.borderColor, tokens.textColor, 0.2);
    vars['--surface-2'] = mix(tokens.cardColor, tokens.textColor, 0.04);
    vars['--row-hover-bg'] = mix(tokens.cardColor, tokens.textColor, 0.05);
    vars['--stat-bg-1'] = tokens.cardColor;
    vars['--stat-bg-2'] = tokens.cardColor;
    vars['--stat-bg-3'] = tokens.cardColor;
    vars['--stat-bg-4'] = tokens.cardColor;
    vars['--stat-border'] = tokens.borderColor;
  }
  if (tokens.font) {
    vars['--font-sans'] = fontStacks[tokens.font];
  }
  if (tokens.fontSize) {
    vars['--font-size-base'] = `${tokens.fontSize / 16}rem`;
    vars['--font-size-sm'] = `${(tokens.fontSize - 1.5) / 16}rem`;
  }
  if (tokens.lineHeight) {
    vars['--line-height'] = String(tokens.lineHeight / 100);
  }
  if (tokens.radius !== null) {
    vars['--radius-sm'] = `${Math.round(tokens.radius * 0.67)}px`;
    vars['--radius-md'] = `${tokens.radius}px`;
    vars['--radius-lg'] = `${Math.round(tokens.radius * 1.4)}px`;
  }
  if (tokens.shadow) {
    vars['--shadow-sm'] = shadows[tokens.shadow][0];
    vars['--shadow-md'] = shadows[tokens.shadow][1];
  }
  return vars;
}

/** Every property tokenVariables can set, so a change of centre removes the old ones. */
const tokenProperties = Object.keys(
  tokenVariables(
    {
      ...emptyTokens,
      primaryHoverColor: '#000000',
      accentColor: '#000000',
      textColor: '#000000',
      mutedTextColor: '#000000',
      pageColor: '#000000',
      cardColor: '#000000',
      borderColor: '#000000',
      font: 1,
      fontSize: 14,
      lineHeight: 150,
      radius: 4,
      shadow: 2,
    },
    '#000000',
  ),
);

/** The variables as an inline style string (for a preview element). */
export function styleText(vars: Record<string, string>): string {
  return Object.entries(vars)
    .map(([name, value]) => `${name}: ${value}`)
    .join('; ');
}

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
  const vars = branding
    ? tokenVariables(branding.tokens ?? emptyTokens, branding.primaryColor)
    : {};
  for (const name of tokenProperties) {
    if (name === '--brand-accent' || name === '--brand-accent-text') {
      continue;
    }
    if (name in vars) {
      root.style.setProperty(name, vars[name]);
    } else {
      root.style.removeProperty(name);
    }
  }
  root.dataset['density'] = branding?.density === 2 ? 'compact' : 'comfortable';

  // The bar above the page on phones, and the installed app's title bar.
  doc
    .querySelector('meta[name="theme-color"]')
    ?.setAttribute('content', branding?.primaryColor ?? defaultPrimaryColor);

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

/** The softest card of the designs (BrandingColors.LightSurface on the server). */
export const cardSurface = '#fbfbfc';

/** Whether the colour stands out on the card surface (the server's rule: at least 3:1). */
export function isReadable(color: string): boolean {
  return contrast(color, cardSurface) >= 3;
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
