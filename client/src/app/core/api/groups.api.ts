import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Enrollment, Group, GroupFilter, GroupInput, WaitingEntry } from './models';
import { AuthService } from '../auth.service';

@Injectable({ providedIn: 'root' })
export class GroupsApi {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);

  /** A teacher gets their own groups (`/api/teacher`, without fees); filters do not apply. */
  list(filter: GroupFilter = {}): Observable<Group[]> {
    if (this.auth.isTeacher()) {
      return this.http.get<Group[]>('/api/teacher/groups');
    }
    let params = new HttpParams();
    for (const key of ['subjectId', 'gradeId', 'teacherId'] as const) {
      const value = filter[key];
      if (value != null) {
        params = params.set(key, String(value));
      }
    }
    if (filter.includeArchived) {
      params = params.set('includeArchived', 'true');
    }
    return this.http.get<Group[]>('/api/groups', { params });
  }

  get(id: number): Observable<Group> {
    return this.http.get<Group>(`${this.auth.apiBase()}/groups/${id}`);
  }

  create(input: GroupInput): Observable<Group> {
    return this.http.post<Group>('/api/groups', input);
  }

  update(id: number, input: GroupInput): Observable<Group> {
    return this.http.put<Group>(`/api/groups/${id}`, input);
  }

  setActive(id: number, active: boolean): Observable<Group> {
    return this.http.post<Group>(`/api/groups/${id}/${active ? 'restore' : 'archive'}`, null);
  }

  enrollments(id: number, includeEnded = false): Observable<Enrollment[]> {
    const params = includeEnded ? new HttpParams().set('includeEnded', 'true') : new HttpParams();
    return this.http.get<Enrollment[]>(`/api/groups/${id}/enrollments`, { params });
  }

  /** Enrolls a student; enrolledOn ("yyyy-MM-dd") defaults to today on the server. */
  enroll(id: number, studentId: number, enrolledOn: string | null = null): Observable<Enrollment> {
    return this.http.post<Enrollment>(`/api/groups/${id}/enrollments`, { studentId, enrolledOn });
  }

  /** Who waits for a seat in the group, first in line first. */
  waiting(id: number): Observable<WaitingEntry[]> {
    return this.http.get<WaitingEntry[]>(`/api/groups/${id}/waiting`);
  }

  /** Adds a student to the waiting list of a full group. */
  wait(id: number, studentId: number, note: string | null): Observable<WaitingEntry> {
    return this.http.post<WaitingEntry>(`/api/groups/${id}/waiting`, { studentId, note });
  }

  stopWaiting(id: number, entryId: number): Observable<WaitingEntry> {
    return this.http.delete<WaitingEntry>(`/api/groups/${id}/waiting/${entryId}`);
  }

  /** Ends an enrollment; leftOn ("yyyy-MM-dd") defaults to today on the server. */
  endEnrollment(
    id: number,
    enrollmentId: number,
    leftOn: string | null = null,
  ): Observable<Enrollment> {
    return this.http.post<Enrollment>(`/api/groups/${id}/enrollments/${enrollmentId}/end`, {
      leftOn,
    });
  }
}
