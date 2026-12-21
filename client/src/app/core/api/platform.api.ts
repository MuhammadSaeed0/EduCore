import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  CentreStatus,
  NewPlatformCentre,
  NewPlatformManager,
  PlatformCentre,
  PlatformCentreInput,
  PlatformCentreSummary,
  PlatformManager,
  PlatformManagerInput,
  PlatformPlan,
} from './models';

/** Platform administration of centres (platform site only). */
@Injectable({ providedIn: 'root' })
export class PlatformApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/platform';

  plans(): Observable<PlatformPlan[]> {
    return this.http.get<PlatformPlan[]>(`${this.base}/plans`);
  }

  centres(): Observable<PlatformCentreSummary[]> {
    return this.http.get<PlatformCentreSummary[]>(`${this.base}/centres`);
  }

  centre(id: number): Observable<PlatformCentre> {
    return this.http.get<PlatformCentre>(`${this.base}/centres/${id}`);
  }

  create(input: NewPlatformCentre): Observable<PlatformCentre> {
    return this.http.post<PlatformCentre>(`${this.base}/centres`, input);
  }

  update(id: number, input: PlatformCentreInput): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(`${this.base}/centres/${id}`, input);
  }

  setStatus(id: number, status: CentreStatus): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(`${this.base}/centres/${id}/status`, { status });
  }

  setPlan(id: number, planId: number): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(`${this.base}/centres/${id}/plan`, { planId });
  }

  addDomain(id: number, hostName: string): Observable<PlatformCentre> {
    return this.http.post<PlatformCentre>(`${this.base}/centres/${id}/domains`, { hostName });
  }

  removeDomain(id: number, domainId: number): Observable<PlatformCentre> {
    return this.http.delete<PlatformCentre>(`${this.base}/centres/${id}/domains/${domainId}`);
  }

  setPrimaryDomain(id: number, domainId: number): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(
      `${this.base}/centres/${id}/domains/${domainId}/primary`,
      null,
    );
  }

  addManager(id: number, input: NewPlatformManager): Observable<PlatformManager> {
    return this.http.post<PlatformManager>(`${this.base}/centres/${id}/managers`, input);
  }

  updateManager(
    id: number,
    managerId: number,
    input: PlatformManagerInput,
  ): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(`${this.base}/centres/${id}/managers/${managerId}`, input);
  }

  setManagerActive(id: number, managerId: number, active: boolean): Observable<PlatformCentre> {
    return this.http.put<PlatformCentre>(
      `${this.base}/centres/${id}/managers/${managerId}/active`,
      { active },
    );
  }

  deleteManager(id: number, managerId: number): Observable<PlatformCentre> {
    return this.http.delete<PlatformCentre>(`${this.base}/centres/${id}/managers/${managerId}`);
  }
}
