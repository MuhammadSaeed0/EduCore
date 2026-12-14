import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { BrandingDensity, BrandingLayout, LoginStyle } from '../branding';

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
  advancedEnabled: boolean;
  effective: { logoVersion: number | null; loginImageVersion: number | null };
}

export interface BrandingInput {
  primaryColor: string | null;
  layout: BrandingLayout;
  density: BrandingDensity;
  loginStyle: LoginStyle;
  receiptFooter: string | null;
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
@Injectable({ providedIn: 'root' })
export class BrandingApi {
  private readonly http = inject(HttpClient);

  private base(centreId: number | null): string {
    return centreId === null ? '/api/branding' : `/api/platform/centres/${centreId}/branding`;
  }

  settings(centreId: number | null): Observable<BrandingSettings> {
    return this.http.get<BrandingSettings>(this.base(centreId));
  }

  update(centreId: number | null, input: BrandingInput): Observable<BrandingSettings> {
    return this.http.put<BrandingSettings>(this.base(centreId), input);
  }

  setImage(
    centreId: number | null,
    image: BrandingImage,
    file: File,
  ): Observable<BrandingSettings> {
    const form = new FormData();
    form.append('file', file);
    return this.http.put<BrandingSettings>(`${this.base(centreId)}/${image}`, form);
  }

  removeImage(centreId: number | null, image: BrandingImage): Observable<BrandingSettings> {
    return this.http.delete<BrandingSettings>(`${this.base(centreId)}/${image}`);
  }

  /** Where to show a stored picture: the centre's public URL, or the platform's copy. */
  imageUrl(centreId: number | null, image: BrandingImage, version: number): string {
    return centreId === null
      ? `/api/centre/${image}?v=${version}`
      : `${this.base(centreId)}/${image}?v=${version}`;
  }
}
