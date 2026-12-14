import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CentreFeatures, FeatureState } from './models';

/**
 * The centre's plan and features; managers switch features of their plan on or off. With a
 * `centreId`, the same for any centre on the platform site.
 */
const base = (centreId: number | null): string =>
  centreId === null ? '/api/features' : `/api/platform/centres/${centreId}/features`;

@Injectable({ providedIn: 'root' })
export class FeaturesApi {
  private readonly http = inject(HttpClient);

  list(centreId: number | null = null): Observable<CentreFeatures> {
    return this.http.get<CentreFeatures>(base(centreId));
  }

  set(key: string, enabled: boolean, centreId: number | null = null): Observable<FeatureState> {
    return this.http.put<FeatureState>(`${base(centreId)}/${key}`, { enabled });
  }
}
