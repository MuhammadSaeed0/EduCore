import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  ScanResult,
  SessionInput,
  SessionSheet,
  SessionSummary,
  StudentAttendanceItem,
  StudentCard,
} from './models';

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

  /** A card read at the door: marks the student present in the group's session today. */
  scan(groupId: number, code: string): Observable<ScanResult> {
    return this.http.post<ScanResult>(`/api/groups/${groupId}/scan`, { code });
  }

  /** The student's attendance card (the server gives a code the first time). */
  card(studentId: number): Observable<StudentCard> {
    return this.http.get<StudentCard>(`/api/students/${studentId}/card`);
  }

  /** A new code for a lost card; the old card stops working. */
  renewCard(studentId: number): Observable<StudentCard> {
    return this.http.post<StudentCard>(`/api/students/${studentId}/card/renew`, null);
  }

  /** Cards of every student in the group today, to print together. */
  groupCards(groupId: number): Observable<StudentCard[]> {
    return this.http.get<StudentCard[]>(`/api/groups/${groupId}/cards`);
  }

  forStudent(studentId: number): Observable<StudentAttendanceItem[]> {
    return this.http.get<StudentAttendanceItem[]>(`/api/students/${studentId}/attendance`);
  }
}
