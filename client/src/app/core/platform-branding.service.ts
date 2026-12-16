import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { CentreBranding, defaultBranding } from './branding';

/**
 * The platform administration site's own look. Stored apart from every centre's on the server,
 * read on the platform host only (the sign-in page included), and never applied to a centre.
 */
@Injectable({ providedIn: 'root' })
export class PlatformBrandingService {
  private readonly http = inject(HttpClient);

  /** Null until loaded, and when it cannot be read (the defaults apply). */
  readonly look = signal<CentreBranding | null>(null);

  /** Loads the look again, e.g. after a super admin saved it. */
  refresh(): void {
    this.http.get<CentreBranding>('/api/platform/branding/view').subscribe({
      next: (look) => this.look.set({ ...defaultBranding, ...look }),
      error: () => this.look.set(null),
    });
  }
}
