import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, catchError, map, of, tap } from 'rxjs';

export interface CentreInfo {
  slug: string;
  name: string;
  currency: string;
  primaryHostName: string | null;
}

export type CentreLookup =
  | { kind: 'ok'; centre: CentreInfo }
  | { kind: 'suspended' }
  | { kind: 'unknown' }
  | { kind: 'offline' };

/** Loads the centre that owns the current domain. The server decides; the client never chooses. */
@Injectable({ providedIn: 'root' })
export class CentreService {
  private readonly http = inject(HttpClient);

  /** The centre of this domain, once loaded. */
  readonly centre = signal<CentreInfo | null>(null);

  current(): Observable<CentreLookup> {
    return this.http.get<CentreInfo>('/api/centre').pipe(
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
        return of<CentreLookup>({ kind: 'offline' });
      }),
    );
  }
}
