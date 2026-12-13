import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CentreFeatures, FeatureState } from './models';

/** The centre's plan and features; managers switch features of their plan on or off. */
@Injectable({ providedIn: 'root' })
export class FeaturesApi {
  private readonly http = inject(HttpClient);

  list(): Observable<CentreFeatures> {
    return this.http.get<CentreFeatures>('/api/features');
  }

  set(key: string, enabled: boolean): Observable<FeatureState> {
    return this.http.put<FeatureState>(`/api/features/${key}`, { enabled });
  }
}
