import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { StudentExamItem } from './exams.api';
import { Group, SessionSummary, StudentAttendanceItem } from './models';
import { PayLine } from './payroll.api';

/** One of the teacher's groups: a group without its monthly fee. */
export type TeacherGroup = Omit<Group, 'monthlyFeePiasters'>;

/** A student of the teacher's group; `phone` only when the manager allows it. */
export interface TeacherStudentRow {
  studentId: number;
  fullName: string;
  phone: string | null;
  /** In the group today; others left and keep their history. */
  isMember: boolean;
  present: number;
  absent: number;
  excused: number;
}

/** A student's attendance and marks in one of the teacher's groups. */
export interface TeacherStudentHistory {
  studentId: number;
  fullName: string;
  phone: string | null;
  groupId: number;
  groupName: string;
  attendance: StudentAttendanceItem[];
  exams: StudentExamItem[];
}

export interface TeacherPayoutItem {
  number: number;
  paidOn: string;
  amountPiasters: number;
}

/** The teacher's own pay for a month: their lines only, read-only. */
export interface TeacherPayroll {
  /** First day of the month, "yyyy-MM-dd". */
  month: string;
  lines: PayLine[];
  duePiasters: number;
  paidPiasters: number;
  remainingPiasters: number;
  payouts: TeacherPayoutItem[];
}

/**
 * The signed-in teacher's own screens (`/api/teacher`). The server answers only for this
 * teacher's groups in this centre: anything else is "not found".
 */
@Injectable({ providedIn: 'root' })
export class TeachingApi {
  private readonly http = inject(HttpClient);

  groups(): Observable<TeacherGroup[]> {
    return this.http.get<TeacherGroup[]>('/api/teacher/groups');
  }

  group(id: number): Observable<TeacherGroup> {
    return this.http.get<TeacherGroup>(`/api/teacher/groups/${id}`);
  }

  students(groupId: number): Observable<TeacherStudentRow[]> {
    return this.http.get<TeacherStudentRow[]>(`/api/teacher/groups/${groupId}/students`);
  }

  student(groupId: number, studentId: number): Observable<TeacherStudentHistory> {
    return this.http.get<TeacherStudentHistory>(
      `/api/teacher/groups/${groupId}/students/${studentId}`,
    );
  }

  /** The group's recorded sessions, newest first (the server defaults to the last 90 days). */
  sessions(groupId: number): Observable<SessionSummary[]> {
    return this.http.get<SessionSummary[]>(`/api/teacher/groups/${groupId}/sessions`);
  }

  /** `month` is "yyyy-MM"; this month when left out. */
  payroll(month?: string): Observable<TeacherPayroll> {
    const params = month ? new HttpParams().set('month', month) : new HttpParams();
    return this.http.get<TeacherPayroll>('/api/teacher/payroll', { params });
  }
}
