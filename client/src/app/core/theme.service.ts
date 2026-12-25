import { DOCUMENT } from '@angular/common';
import { Injectable, computed, inject, signal } from '@angular/core';

export type ThemeId = 'tabler' | 'brightleaf' | 'urbix' | 'sneat' | 'shams';

/** One of the app's looks. Each has a stylesheet in src/themes that sets every design token. */
export interface Theme {
  id: ThemeId;
  nameAr: string;
  nameEn: string;
  description: string;
  /** Colours shown on the theme's card: page, surface, primary, menu. */
  swatches: [string, string, string, string];
  layout: 'sidebar' | 'topnav';
  /** The design's own values, shown by the appearance editor as "the design's default". */
  defaults: ThemeDefaults;
}

export interface ThemeDefaults {
  primary: string;
  primaryHover: string;
  text: string;
  muted: string;
  page: string;
  card: string;
  border: string;
  /** CSS pixels. */
  fontSize: number;
  /** Hundredths. */
  lineHeight: number;
  /** Control radius in CSS pixels. */
  radius: number;
}

export const themes: readonly Theme[] = [
  {
    id: 'tabler',
    nameAr: 'منظم',
    nameEn: 'Tabler',
    description: 'خطوط رفيعة وزوايا صغيرة، وجداول كثيفة.',
    swatches: ['#F5F6F8', '#FBFBFC', '#066FD1', '#F8F9FA'],
    layout: 'sidebar',
    defaults: {
      primary: '#066fd1',
      primaryHover: '#0559a8',
      text: '#182433',
      muted: '#5a6675',
      page: '#f5f6f8',
      card: '#fbfbfc',
      border: '#d9dee5',
      fontSize: 14,
      lineHeight: 150,
      radius: 6,
    },
  },
  {
    id: 'brightleaf',
    nameAr: 'ورقة خضراء',
    nameEn: 'Brightleaf',
    description: 'قائمة خضراء داكنة ولمسة برتقالية دافئة.',
    swatches: ['#F4F1E8', '#FBF9F4', '#006C50', '#1B372B'],
    layout: 'sidebar',
    defaults: {
      primary: '#006c50',
      primaryHover: '#00563f',
      text: '#1f2a24',
      muted: '#5b685f',
      page: '#f4f1e8',
      card: '#fbf9f4',
      border: '#ddd4c0',
      fontSize: 16,
      lineHeight: 165,
      radius: 12,
    },
  },
  {
    id: 'urbix',
    nameAr: 'مربعات ملونة',
    nameEn: 'Urbix',
    description: 'بطاقات أرقام ملونة بأيقونات واضحة.',
    swatches: ['#F4F5F8', '#FBFBFC', '#5B66EB', '#FBFBFC'],
    layout: 'sidebar',
    defaults: {
      primary: '#5b66eb',
      primaryHover: '#4c57db',
      text: '#2b2b36',
      muted: '#62626d',
      page: '#f4f5f8',
      card: '#fbfbfc',
      border: '#dcdce5',
      fontSize: 14,
      lineHeight: 150,
      radius: 8,
    },
  },
  {
    id: 'sneat',
    nameAr: 'ناعم',
    nameEn: 'Sneat',
    description: 'زوايا مستديرة وظلال خفيفة ولون بنفسجي هادئ.',
    swatches: ['#F4F4F8', '#FBFBFC', '#5A5DE0', '#FBFBFC'],
    layout: 'sidebar',
    defaults: {
      primary: '#5a5de0',
      primaryHover: '#4e51d1',
      text: '#435568',
      muted: '#566778',
      page: '#f4f4f8',
      card: '#fbfbfc',
      border: '#dedee8',
      fontSize: 15,
      lineHeight: 160,
      radius: 8,
    },
  },
  {
    id: 'shams',
    nameAr: 'شمس',
    nameEn: 'Shams',
    description: 'شريط علوي بلون المركز والقائمة تحته، بدون قائمة جانبية.',
    swatches: ['#F2F4F4', '#FAFBFB', '#2F8179', '#2F8179'],
    layout: 'topnav',
    defaults: {
      primary: '#2f8179',
      primaryHover: '#256a63',
      text: '#1f2a2a',
      muted: '#5a6868',
      page: '#f2f4f4',
      card: '#fafbfb',
      border: '#d8dede',
      fontSize: 15,
      lineHeight: 165,
      radius: 16,
    },
  },
];

export const defaultThemeId: ThemeId = 'tabler';
/** Prefix of the stored choice; the centre's slug follows, so each centre keeps its own. */
export const themeStorageKey = 'educore.theme';
/** The design last applied in this browser, used before the centre loads to avoid a flash. */
const lastAppliedKey = 'educore.theme.applied';

export function isThemeId(value: unknown): value is ThemeId {
  return typeof value === 'string' && themes.some((t) => t.id === value);
}

/** What the platform allows a centre (see CentreBranding.themes) and whether it may switch. */
export interface ThemeRules {
  /** The centre's slug, to keep each centre's choice apart; null on the platform site. */
  scope: string | null;
  allowed: string[];
  default: string;
  /** The theme_switcher feature. Off: only the default design. */
  switcher: boolean;
}

/**
 * The look of the app. The platform decides per centre which designs it may use and which it
 * opens in (theme_switcher off: only that one). With two or more allowed, the choice made on the
 * home page is kept in this browser for this centre, and falls back to the platform's default.
 * Sets data-theme on <html>; the theme stylesheets do the rest. Presentation only.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly doc = inject(DOCUMENT);
  private readonly id = signal<ThemeId>(this.lastApplied());
  private readonly rules = signal<ThemeRules>({
    scope: null,
    allowed: [defaultThemeId],
    default: defaultThemeId,
    switcher: false,
  });

  readonly themes = themes;
  readonly current = computed(() => this.id());
  readonly theme = computed(() => themes.find((t) => t.id === this.id()) ?? themes[0]);
  readonly topNav = computed(() => this.theme().layout === 'topnav');
  /** The designs this centre may choose from, in the platform's order. */
  readonly options = computed(() => {
    const rules = this.rules();
    const ids = rules.switcher ? rules.allowed : [rules.default];
    return ids
      .map((id) => themes.find((t) => t.id === id))
      .filter((t): t is Theme => t !== undefined);
  });
  /** Whether there is anything to choose: the switcher is on and two or more designs are allowed. */
  readonly canSwitch = computed(() => this.options().length > 1);

  constructor() {
    this.apply(this.id());
  }

  /** Applies the platform's rules for the loaded centre (or the platform site, with defaults). */
  configure(rules: ThemeRules): void {
    const fallback = isThemeId(rules.default) ? rules.default : defaultThemeId;
    const allowed = rules.allowed.filter(isThemeId);
    this.rules.set({
      ...rules,
      default: fallback,
      allowed: allowed.length > 0 ? allowed : [fallback],
    });
    const stored = this.read(this.storageKey());
    const options = this.options().map((t) => t.id);
    this.show(stored && options.includes(stored) ? stored : fallback);
  }

  /** Switches to one of the allowed designs and remembers it for this centre. */
  setTheme(id: ThemeId): void {
    if (!this.options().some((t) => t.id === id)) {
      return;
    }
    this.show(id);
    this.write(this.storageKey(), id);
  }

  /**
   * Forgets this browser's own pick for the centre, so the next configure opens it in the
   * centre's design (after a manager saves a new one).
   */
  forgetChoice(): void {
    try {
      this.doc.defaultView?.localStorage.removeItem(this.storageKey());
    } catch {
      // Storage can be off (private mode); nothing was kept then.
    }
  }

  private show(id: ThemeId): void {
    this.id.set(id);
    this.apply(id);
    this.write(lastAppliedKey, id);
  }

  private storageKey(): string {
    const scope = this.rules().scope;
    return scope ? `${themeStorageKey}.${scope}` : themeStorageKey;
  }

  private lastApplied(): ThemeId {
    const stored = this.read(lastAppliedKey);
    return stored ?? defaultThemeId;
  }

  private read(key: string): ThemeId | null {
    try {
      const value = this.doc.defaultView?.localStorage.getItem(key);
      return isThemeId(value) ? value : null;
    } catch {
      return null;
    }
  }

  private write(key: string, value: string): void {
    try {
      this.doc.defaultView?.localStorage.setItem(key, value);
    } catch {
      // Storage can be off (private mode); the choice then lasts for this visit.
    }
  }

  private apply(id: ThemeId): void {
    this.doc.documentElement.dataset['theme'] = id;
  }
}
