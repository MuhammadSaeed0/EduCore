import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AuthService } from '../auth.service';
import {
  AbsenceQuery,
  AbsenceReport,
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
  /** A teacher's sheets go through `/api/teacher` (their own groups only). */
  private readonly base = inject(AuthService).apiBase;

  /** Who missed sessions in a month, most absences first. */
  absences(query: AbsenceQuery): Observable<AbsenceReport> {
    let params = new HttpParams().set('month', query.month);
    if (query.groupId !== null) {
      params = params.set('groupId', query.groupId);
    }
    params = params.set('minAbsences', query.minAbsences);
    if (query.consecutiveOnly) {
      params = params.set('consecutiveOnly', true);
    }
    if (query.consecutive) {
      params = params.set('consecutive', query.consecutive);
    }
    return this.http.get<AbsenceReport>('/api/reports/absences', { params });
  }

  /** A group's recorded sessions, newest first (the server defaults to the last 90 days). */
  sessions(groupId: number, from?: string, to?: string): Observable<SessionSummary[]> {
    let params = new HttpParams();
    if (from) {
      params = params.set('from', from);
    }
    if (to) {
      params = params.set('to', to);
    }
    return this.http.get<SessionSummary[]>(`${this.base()}/groups/${groupId}/sessions`, { params });
  }

  sheet(groupId: number, date: string): Observable<SessionSheet> {
    return this.http.get<SessionSheet>(`${this.base()}/groups/${groupId}/sessions/${date}`);
  }

  save(groupId: number, date: string, input: SessionInput): Observable<SessionSheet> {
    return this.http.put<SessionSheet>(`${this.base()}/groups/${groupId}/sessions/${date}`, input);
  }

  /** A card read at the door: marks the student present in the group's session today. */
  scan(groupId: number, code: string): Observable<ScanResult> {
    return this.http.post<ScanResult>(`/api/groups/${groupId}/scan`, { code });
  }

  /** The student's attendance cards, one for each group they are in today. */
  studentCards(studentId: number): Observable<StudentCard[]> {
    return this.http.get<StudentCard[]>(`/api/students/${studentId}/cards`);
  }

  /** Cards of every student in the group today, to print together. */
  groupCards(groupId: number): Observable<StudentCard[]> {
    return this.http.get<StudentCard[]>(`/api/groups/${groupId}/cards`);
  }

  forStudent(studentId: number): Observable<StudentAttendanceItem[]> {
    return this.http.get<StudentAttendanceItem[]>(`/api/students/${studentId}/attendance`);
  }
}
