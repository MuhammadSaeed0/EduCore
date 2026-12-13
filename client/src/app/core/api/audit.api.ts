import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AuditArea, AuditItem, PagedResult } from './models';

/** The audit trail: the centre's own (managers), or any centre's (platform admins). */
@Injectable({ providedIn: 'root' })
export class AuditApi {
  private readonly http = inject(HttpClient);

  list(area: AuditArea | null, page: number): Observable<PagedResult<AuditItem>> {
    return this.http.get<PagedResult<AuditItem>>('/api/audit', { params: params(area, page) });
  }

  forCentre(
    centreId: number,
    area: AuditArea | null,
    page: number,
  ): Observable<PagedResult<AuditItem>> {
    return this.http.get<PagedResult<AuditItem>>(`/api/platform/centres/${centreId}/audit`, {
      params: params(area, page),
    });
  }
}

function params(area: AuditArea | null, page: number): HttpParams {
  let result = new HttpParams().set('page', page);
  if (area) {
    result = result.set('area', area);
  }
  return result;
}
