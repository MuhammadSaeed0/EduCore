import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { PagedResult, Student, StudentInput, StudentListItem, StudentQuery } from './models';

/** The centre's students. Searching and paging happen on the server. */
@Injectable({ providedIn: 'root' })
export class StudentsApi {
  private readonly http = inject(HttpClient);

  list(query: StudentQuery = {}): Observable<PagedResult<StudentListItem>> {
    let params = new HttpParams();
    const search = query.search?.trim();
    if (search) {
      params = params.set('search', search);
    }
    for (const key of ['gradeId', 'groupId', 'page', 'pageSize'] as const) {
      const value = query[key];
      if (value != null) {
        params = params.set(key, String(value));
      }
    }
    if (query.includeArchived) {
      params = params.set('includeArchived', 'true');
    }
    return this.http.get<PagedResult<StudentListItem>>('/api/students', { params });
  }

  get(id: number): Observable<Student> {
    return this.http.get<Student>(`/api/students/${id}`);
  }

  create(input: StudentInput): Observable<Student> {
    return this.http.post<Student>('/api/students', input);
  }

  update(id: number, input: StudentInput): Observable<Student> {
    return this.http.put<Student>(`/api/students/${id}`, input);
  }

  setActive(id: number, active: boolean): Observable<Student> {
    return this.http.post<Student>(`/api/students/${id}/${active ? 'restore' : 'archive'}`, null);
  }
}
