import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { archivedParam } from './catalog.api';
import { Teacher, TeacherInput } from './models';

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
}
