import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { archivedParam } from './catalog.api';
import { Teacher, TeacherInput, TemporaryPassword } from './models';

/** A teacher's own sign-in account; `exists` false when the manager has not made one. */
export interface TeacherAccount {
  teacherId: number;
  exists: boolean;
  email: string | null;
  phone: string | null;
  isActive: boolean;
  /** The teacher may see their students' phone numbers. */
  showStudentPhones: boolean;
}

export interface TeacherAccountInput {
  email: string | null;
  phone: string | null;
  password: string;
  showStudentPhones: boolean;
}

@Injectable({ providedIn: 'root' })
export class TeachersApi {
  private readonly http = inject(HttpClient);

  list(includeArchived = false): Observable<Teacher[]> {
    return this.http.get<Teacher[]>('/api/teachers', { params: archivedParam(includeArchived) });
  }

  create(input: TeacherInput): Observable<Teacher> {
    return this.http.post<Teacher>('/api/teachers', input);
  }

  update(id: number, input: TeacherInput): Observable<Teacher> {
    return this.http.put<Teacher>(`/api/teachers/${id}`, input);
  }

  setActive(id: number, active: boolean): Observable<Teacher> {
    return this.http.post<Teacher>(`/api/teachers/${id}/${active ? 'restore' : 'archive'}`, null);
  }

  /** The teacher's own account (managers only). */
  account(id: number): Observable<TeacherAccount> {
    return this.http.get<TeacherAccount>(`/api/teachers/${id}/account`);
  }

  createAccount(id: number, input: TeacherAccountInput): Observable<TeacherAccount> {
    return this.http.post<TeacherAccount>(`/api/teachers/${id}/account`, input);
  }

  setAccountActive(id: number, active: boolean): Observable<TeacherAccount> {
    return this.http.put<TeacherAccount>(`/api/teachers/${id}/account/active`, { active });
  }

  /** Makes a temporary password; the person chooses their own when they sign in with it. */
  resetAccountPassword(id: number): Observable<TemporaryPassword> {
    return this.http.post<TemporaryPassword>(`/api/teachers/${id}/account/password`, null);
  }

  setAccountPhones(id: number, showStudentPhones: boolean): Observable<TeacherAccount> {
    return this.http.put<TeacherAccount>(`/api/teachers/${id}/account/phones`, {
      showStudentPhones,
    });
  }

  /** Refused with `has_records` once the account recorded something. */
  deleteAccount(id: number): Observable<TeacherAccount> {
    return this.http.delete<TeacherAccount>(`/api/teachers/${id}/account`);
  }
}
