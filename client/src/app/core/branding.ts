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
