import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { NewStaffInput, StaffDetailsInput, StaffUser } from './models';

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

  setPassword(id: number, password: string): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/password`, { password });
  }
}
