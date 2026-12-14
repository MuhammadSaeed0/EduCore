import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { NewStaffInput, StaffUser } from './models';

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

  setRole(id: number, role: string): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/role`, { role });
  }

  setActive(id: number, active: boolean): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/active`, { active });
  }

  setPassword(id: number, password: string): Observable<StaffUser> {
    return this.http.put<StaffUser>(`/api/users/${id}/password`, { password });
  }
}
