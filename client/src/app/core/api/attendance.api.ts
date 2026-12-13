import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SessionInput, SessionSheet, SessionSummary, StudentAttendanceItem } from './models';

/** Attendance sheets per group and day (dates are "yyyy-MM-dd"). */
@Injectable({ providedIn: 'root' })
export class AttendanceApi {
  private readonly http = inject(HttpClient);

  /** A group's recorded sessions, newest first (the server defaults to the last 90 days). */
  sessions(groupId: number, from?: string, to?: string): Observable<SessionSummary[]> {
    let params = new HttpParams();
    if (from) {
      params = params.set('from', from);
    }
    if (to) {
      params = params.set('to', to);
    }
    return this.http.get<SessionSummary[]>(`/api/groups/${groupId}/sessions`, { params });
  }

  sheet(groupId: number, date: string): Observable<SessionSheet> {
    return this.http.get<SessionSheet>(`/api/groups/${groupId}/sessions/${date}`);
  }

  save(groupId: number, date: string, input: SessionInput): Observable<SessionSheet> {
    return this.http.put<SessionSheet>(`/api/groups/${groupId}/sessions/${date}`, input);
  }

  forStudent(studentId: number): Observable<StudentAttendanceItem[]> {
    return this.http.get<StudentAttendanceItem[]>(`/api/students/${studentId}/attendance`);
  }
}
