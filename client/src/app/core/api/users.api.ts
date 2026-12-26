import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  NewStaffInput,
  StaffDetailsInput,
  StaffTitle,
  StaffUser,
  TemporaryPassword,
} from './models';

/** The centre's staff accounts (managers only). */
@Injectable({ providedIn: 'root' })
export class UsersApi {
  private readonly http = inject(HttpClient);

  list(): Observable<StaffUser[]> {
    return this.http.get<StaffUser[]>('/api/users');
  }

  add(input: NewStaffInput): Observable<StaffUser> {
    return this.http.post<StaffUser>('/api/users', input);
  }

  update(id: number, input: StaffDetailsInput): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}`, input);
  }

  /** Refused with `has_records` for an account that recorded money or settings. */
  delete(id: number): Observable<StaffUser> {
    return this.http.delete<StaffUser>(`/api/users/${id}`);
  }

  setRole(id: number, role: string): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/role`, { role });
  }

  setActive(id: number, active: boolean): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/active`, { active });
  }

  /** The employee's whole set; what is left out is taken away. Refused with `is_manager` for a manager. */
  setPermissions(id: number, permissions: readonly string[]): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/permissions`, { permissions });
  }

  /** Makes a temporary password; the person chooses their own when they sign in with it. */
  resetPassword(id: number): Observable<TemporaryPassword> {
    return this.http.post<TemporaryPassword>(`/api/users/${id}/password`, null);
  }

  /** The owner only: makes a manager a master manager, or an ordinary one again. */
  setMaster(id: number, master: boolean): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/master`, { master });
  }

  /** Gives an employee a job title (its permissions), or null for permissions of their own. */
  setTitle(id: number, titleId: number | null): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/title`, { titleId });
  }
}

/** The input for a job title: its name and its whole set of permissions. */
export interface StaffTitleInput {
  name: string;
  permissions: readonly string[];
}

/** The centre's job titles for employees (managers only). */
@Injectable({ providedIn: 'root' })
export class StaffTitlesApi {
  private readonly http = inject(HttpClient);

  list(): Observable<StaffTitle[]> {
    return this.http.get<StaffTitle[]>('/api/staff-titles');
  }

  add(input: StaffTitleInput): Observable<StaffTitle> {
    return this.http.post<StaffTitle>('/api/staff-titles', input);
  }

  update(id: number, input: StaffTitleInput): Observable<StaffTitle> {
    return this.http.put<StaffTitle>(`/api/staff-titles/${id}`, input);
  }

  delete(id: number): Observable<StaffTitle> {
    return this.http.delete<StaffTitle>(`/api/staff-titles/${id}`);
  }
}
