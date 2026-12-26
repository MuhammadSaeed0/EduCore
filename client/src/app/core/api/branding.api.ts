import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  BrandingDensity,
  BrandingFont,
  BrandingLayout,
  BrandingShadow,
  BrandingTokens,
  LoginStyle,
  ThemeChoice,
} from '../branding';
import { AppIcons, appIconSizes } from '../app-icons';

export type BrandingImage = 'logo' | 'login-image';

/** What the centre chose, plus whether the advanced choices are open to it. */
export interface BrandingSettings {
  primaryColor: string | null;
  layout: BrandingLayout;
  density: BrandingDensity;
  loginStyle: LoginStyle;
  receiptFooter: string | null;
  hasLogo: boolean;
  hasLoginImage: boolean;
  /** Whether the installed app's icons were drawn from the current logo. */
  hasAppIcons: boolean;
  advancedEnabled: boolean;
  effective: { logoVersion: number | null; loginImageVersion: number | null };
  /** The fine tuning the centre saved; null fields use the design's own value. */
  tokens: BrandingTokens;
  /** The designs the platform allows the centre (none narrowed: all), and the one it opens in. */
  themes: ThemeChoice;
  themeSwitcherEnabled: boolean;
  /** Colours, fonts, shape and designs of the centre's own; without it, the logo and footer only. */
  lookEnabled: boolean;
}

export interface GeneralInput {
  layout: BrandingLayout;
  loginStyle: LoginStyle;
  receiptFooter: string | null;
}

export interface ColorsInput {
  primaryColor: string | null;
  primaryHoverColor: string | null;
  accentColor: string | null;
}

/** All five or none. */
export interface TextColorsInput {
  textColor: string | null;
  mutedTextColor: string | null;
  pageColor: string | null;
  cardColor: string | null;
  borderColor: string | null;
}

export interface FontsInput {
  font: BrandingFont | null;
  fontSize: number | null;
  lineHeight: number | null;
}

export interface ShapeInput {
  radius: number | null;
  density: BrandingDensity;
  shadow: BrandingShadow | null;
}

/**
 * The theme the centre opens in. Only the platform sends `allowed`, the themes the centre may use;
 * a manager picks one of them.
 */
export interface ThemesInput {
  allowed?: string[];
  default: string;
}

/** One save per section: a section that is sent replaces that section, the others stay. */
export interface BrandingInput {
  general?: GeneralInput;
  colors?: ColorsInput;
  textColors?: TextColorsInput;
  fonts?: FontsInput;
  shape?: ShapeInput;
  themes?: ThemesInput;
}

/** Limits the server enforces; checked here first so a large file is not sent for nothing. */
export const imageMaxBytes: Record<BrandingImage, number> = {
  logo: 200 * 1024,
  'login-image': 1024 * 1024,
};

/**
 * A centre's look: the signed-in manager's own centre, or with a centre id, any centre on the
 * platform site (same rules on the server).
 */
/**
 * Whose look: null for the signed-in manager's own centre, a centre id on the platform site,
 * or 'platform' for the platform site's own look.
 */
export type BrandingTarget = number | null | 'platform';

@Injectable({ providedIn: 'root' })
export class BrandingApi {
  private readonly http = inject(HttpClient);

  private base(centreId: BrandingTarget): string {
    if (centreId === 'platform') {
      return '/api/platform/branding';
    }
    return centreId === null ? '/api/branding' : `/api/platform/centres/${centreId}/branding`;
  }

  settings(centreId: BrandingTarget): Observable<BrandingSettings> {
    return this.http.get<BrandingSettings>(this.base(centreId));
  }

  update(centreId: BrandingTarget, input: BrandingInput): Observable<BrandingSettings> {
    return this.http.put<BrandingSettings>(this.base(centreId), input);
  }

  setImage(
    centreId: BrandingTarget,
    image: BrandingImage,
    file: File,
  ): Observable<BrandingSettings> {
    const form = new FormData();
    form.append('file', file);
    return this.http.put<BrandingSettings>(`${this.base(centreId)}/${image}`, form);
  }

  /** The installed app's icons, drawn from the logo of this version. */
  setAppIcons(
    centreId: BrandingTarget,
    logoVersion: number,
    icons: AppIcons,
  ): Observable<BrandingSettings> {
    const form = new FormData();
    for (const size of appIconSizes) {
      form.append(`icon${size}`, icons[size], `icon${size}.png`);
    }
    return this.http.put<BrandingSettings>(
      `${this.base(centreId)}/app-icons?v=${logoVersion}`,
      form,
    );
  }

  removeImage(centreId: BrandingTarget, image: BrandingImage): Observable<BrandingSettings> {
    return this.http.delete<BrandingSettings>(`${this.base(centreId)}/${image}`);
  }

  /** Where to show a stored picture: the centre's public URL, or the platform's copy. */
  imageUrl(centreId: BrandingTarget, image: BrandingImage, version: number): string {
    return centreId === null
      ? `/api/centre/${image}?v=${version}`
      : `${this.base(centreId)}/${image}?v=${version}`;
  }
}
