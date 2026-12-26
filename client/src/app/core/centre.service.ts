import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, catchError, map, of, shareReplay, tap } from 'rxjs';
import { CentreBranding, defaultBranding } from './branding';

export interface CentreInfo {
  slug: string;
  name: string;
  currency: string;
  primaryHostName: string | null;
  phone: string | null;
  address: string | null;
  /** Keys of the features that are on. For display only: the API enforces them. */
  features: string[];
  /** The centre's colours, layout, pictures and receipt footer, as they apply now. */
  branding: CentreBranding;
}

export type CentreLookup =
  | { kind: 'ok'; centre: CentreInfo }
  | { kind: 'suspended' }
  | { kind: 'unknown' }
  | { kind: 'platform' }
  /** No answer at all: no connection. */
  | { kind: 'offline' }
  /** The site answered, but not with the centre: most often it is being updated. */
  | { kind: 'unavailable' };

/**
 * Loads the centre that owns the current domain, or learns that this is the platform
 * administration site. The server decides; the client never chooses.
 */
@Injectable({ providedIn: 'root' })
export class CentreService {
  private readonly http = inject(HttpClient);

  /** The centre of this domain, once loaded. */
  readonly centre = signal<CentreInfo | null>(null);

  /** True on the platform administration site. */
  readonly isPlatform = signal(false);

  private lookup: Observable<CentreLookup> | null = null;

  /** Whether a feature is on for this centre (false until the centre is loaded). */
  hasFeature(key: string): boolean {
    return this.centre()?.features.includes(key) ?? false;
  }

  /** The centre of this domain; loaded once and shared. */
  current(): Observable<CentreLookup> {
    const known = this.centre();
    this.lookup ??= known ? of<CentreLookup>({ kind: 'ok', centre: known }) : this.load();
    return this.lookup;
  }

  /** Loads the centre again, e.g. after its features were switched. */
  refresh(): Observable<CentreLookup> {
    this.lookup = this.load();
    return this.lookup;
  }

  private load(): Observable<CentreLookup> {
    return this.http.get<CentreInfo>('/api/centre').pipe(
      map((centre) => ({
        ...centre,
        phone: centre.phone ?? null,
        address: centre.address ?? null,
        branding: { ...defaultBranding, ...centre.branding },
      })),
      tap((centre) => this.centre.set(centre)),
      map((centre): CentreLookup => ({ kind: 'ok', centre })),
      catchError((error: HttpErrorResponse) => {
        const code = (error.error as { code?: string } | null)?.code;
        if (error.status === 403 && code === 'centre_suspended') {
          return of<CentreLookup>({ kind: 'suspended' });
        }
        if (error.status === 404 && code === 'unknown_domain') {
          return of<CentreLookup>({ kind: 'unknown' });
        }
        if (error.status === 404 && code === 'platform_site') {
          this.isPlatform.set(true);
          return of<CentreLookup>({ kind: 'platform' });
        }
        return of<CentreLookup>({ kind: error.status === 0 ? 'offline' : 'unavailable' });
      }),
      shareReplay(1),
    );
  }
}
