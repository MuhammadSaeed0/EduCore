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
}

export const themes: readonly Theme[] = [
  {
    id: 'tabler',
    nameAr: 'منظم',
    nameEn: 'Tabler',
    description: 'خطوط رفيعة وزوايا صغيرة، وجداول كثيفة.',
    swatches: ['#FAFAFA', '#FFFFFF', '#066FD1', '#FAFAFA'],
    layout: 'sidebar',
  },
  {
    id: 'brightleaf',
    nameAr: 'ورقة خضراء',
    nameEn: 'Brightleaf',
    description: 'قائمة خضراء داكنة ولمسة برتقالية دافئة.',
    swatches: ['#FEFBF1', '#FFFFFF', '#006C50', '#1B372B'],
    layout: 'sidebar',
  },
  {
    id: 'urbix',
    nameAr: 'مربعات ملونة',
    nameEn: 'Urbix',
    description: 'بطاقات أرقام ملونة بأيقونات واضحة.',
    swatches: ['#F5F5F7', '#FFFFFF', '#5B66EB', '#FFFFFF'],
    layout: 'sidebar',
  },
  {
    id: 'sneat',
    nameAr: 'ناعم',
    nameEn: 'Sneat',
    description: 'زوايا مستديرة وظلال خفيفة ولون بنفسجي هادئ.',
    swatches: ['#F5F5F9', '#FFFFFF', '#5A5DE0', '#FFFFFF'],
    layout: 'sidebar',
  },
  {
    id: 'shams',
    nameAr: 'شمس',
    nameEn: 'Shams',
    description: 'شريط علوي بلون المركز والقائمة تحته، بدون قائمة جانبية.',
    swatches: ['#F4F5F5', '#FFFFFF', '#2F8179', '#2F8179'],
    layout: 'topnav',
  },
];

export const defaultThemeId: ThemeId = 'tabler';
export const themeStorageKey = 'educore.theme';

function isThemeId(value: unknown): value is ThemeId {
  return typeof value === 'string' && themes.some((t) => t.id === value);
}

/**
 * The look of this browser: the stored choice, else ?theme= in the address, else the default.
 * Sets data-theme on <html>; the theme stylesheets do the rest. Presentation only.
 */
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly doc = inject(DOCUMENT);
  private readonly id = signal<ThemeId>(this.initial());

  readonly themes = themes;
  readonly current = computed(() => this.id());
  readonly theme = computed(() => themes.find((t) => t.id === this.id()) ?? themes[0]);
  readonly topNav = computed(() => this.theme().layout === 'topnav');

  constructor() {
    this.apply(this.id());
  }

  setTheme(id: ThemeId): void {
    if (!isThemeId(id)) {
      return;
    }
    this.id.set(id);
    this.apply(id);
    try {
      this.doc.defaultView?.localStorage.setItem(themeStorageKey, id);
    } catch {
      // Storage can be off (private mode); the choice then lasts for this visit.
    }
  }

  private initial(): ThemeId {
    const win = this.doc.defaultView;
    try {
      const stored = win?.localStorage.getItem(themeStorageKey);
      if (isThemeId(stored)) {
        return stored;
      }
    } catch {
      // Fall through to the address and the default.
    }
    const fromQuery = new URLSearchParams(win?.location.search ?? '').get('theme');
    return isThemeId(fromQuery) ? fromQuery : defaultThemeId;
  }

  private apply(id: ThemeId): void {
    this.doc.documentElement.dataset['theme'] = id;
  }
}
