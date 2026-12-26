import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SharedReport } from './models';

/** A link that still opens a student's monthly report. */
export interface ReportLink {
  id: number;
  /** "yyyy-MM-01" */
  month: string;
  createdByName: string;
  createdAtUtc: string;
  expiresAtUtc: string;
}

/** A new link in the WhatsApp message that carries it to the guardian. */
export interface ReportLinkMessage {
  /** The WhatsApp number in international form, digits only. */
  phone: string;
  text: string;
  url: string;
  expiresAtUtc: string;
}

/** Read-only links to a student's monthly report, opened without signing in. */
@Injectable({ providedIn: 'root' })
export class ReportLinksApi {
  private readonly http = inject(HttpClient);

  /** Makes a link for the month ("yyyy-MM"). The server gives it once. */
  create(studentId: number, month: string): Observable<ReportLinkMessage> {
    return this.http.post<ReportLinkMessage>(`/api/students/${studentId}/report-links`, null, {
      params: { month },
    });
  }

  list(studentId: number): Observable<ReportLink[]> {
    return this.http.get<ReportLink[]>(`/api/students/${studentId}/report-links`);
  }

  revoke(studentId: number, id: number): Observable<void> {
    return this.http.delete<void>(`/api/students/${studentId}/report-links/${id}`);
  }

  /** The report behind a link, for whoever holds it. */
  read(token: string): Observable<SharedReport> {
    return this.http.get<SharedReport>(`/api/shared-reports/${encodeURIComponent(token)}`);
  }
}
