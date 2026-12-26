import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface AlertGroup {
  id: number;
  name: string;
  students: number;
  capacity: number;
}

export interface AlertLimit {
  key: string;
  name: string;
  usage: number;
  value: number;
}

interface AlertBase {
  /** Changes with what is in the alert: only what was seen is dismissed. */
  version: string;
  /** Students, groups or limits, by the kind. */
  count: number;
}

/** One line of the bell's panel. Lists hold the first few; `count` has them all. */
export type CentreAlert =
  | (AlertBase & { kind: 'absences'; names: string[]; inARow: number })
  | (AlertBase & { kind: 'money_due'; month: string; totalPiasters: number })
  | (AlertBase & { kind: 'groups'; groups: AlertGroup[] })
  | (AlertBase & { kind: 'limits'; limits: AlertLimit[] });

export interface AlertSettings {
  /** Unexcused absences in a row, from 2 to 10. */
  absencesInARow: number;
  /** A day every month has: 1 to 28. */
  dueAfterDay: number;
}

/** What needs attention in the centre now, for managers and employees. */
@Injectable({ providedIn: 'root' })
export class AlertsApi {
  private readonly http = inject(HttpClient);

  list(): Observable<CentreAlert[]> {
    return this.http.get<CentreAlert[]>('/api/alerts');
  }

  /** Hides it for the signed-in person until something new is in it; answers what is left. */
  dismiss(alert: CentreAlert): Observable<CentreAlert[]> {
    return this.http.post<CentreAlert[]>(`/api/alerts/${alert.kind}/dismiss`, {
      version: alert.version,
    });
  }

  /** Managers only, as is saving them. */
  settings(): Observable<AlertSettings> {
    return this.http.get<AlertSettings>('/api/alerts/settings');
  }

  saveSettings(settings: AlertSettings): Observable<AlertSettings> {
    return this.http.put<AlertSettings>('/api/alerts/settings', settings);
  }
}
