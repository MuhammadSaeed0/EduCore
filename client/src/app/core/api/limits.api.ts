import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** One limit of a centre: how much is used, and the most allowed (null when unlimited). */
export interface LimitState {
  key: string;
  name: string;
  usage: number;
  value: number | null;
  isUnlimited: boolean;
  /** What the centre's plan sets by itself; null where it sets nothing. */
  planValue: number | null;
}

export interface LimitInput {
  key: string;
  value: number | null;
  isUnlimited: boolean;
}

/**
 * The centre's limits. A centre reads its own; only the platform sets them, with `centreId`.
 * There is no write endpoint on centre hosts.
 */
@Injectable({ providedIn: 'root' })
export class LimitsApi {
  private readonly http = inject(HttpClient);

  list(centreId: number | null = null): Observable<LimitState[]> {
    return this.http.get<LimitState[]>(
      centreId === null ? '/api/limits' : `/api/platform/centres/${centreId}/limits`,
    );
  }

  set(centreId: number, limits: LimitInput[]): Observable<LimitState[]> {
    return this.http.put<LimitState[]>(`/api/platform/centres/${centreId}/limits`, { limits });
  }
}
