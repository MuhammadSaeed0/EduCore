import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Grade, Subject } from './models';

/** The centre's grades and subjects. */
@Injectable({ providedIn: 'root' })
export class CatalogApi {
  private readonly http = inject(HttpClient);

  grades(includeArchived = false): Observable<Grade[]> {
    return this.http.get<Grade[]>('/api/grades', { params: archivedParam(includeArchived) });
  }

  createGrade(name: string, sortOrder: number): Observable<Grade> {
    return this.http.post<Grade>('/api/grades', { name, sortOrder });
  }

  updateGrade(id: number, name: string, sortOrder: number): Observable<Grade> {
    return this.http.put<Grade>(`/api/grades/${id}`, { name, sortOrder });
  }

  setGradeActive(id: number, active: boolean): Observable<Grade> {
    return this.http.post<Grade>(`/api/grades/${id}/${active ? 'restore' : 'archive'}`, null);
  }

  subjects(includeArchived = false): Observable<Subject[]> {
    return this.http.get<Subject[]>('/api/subjects', { params: archivedParam(includeArchived) });
  }

  createSubject(name: string): Observable<Subject> {
    return this.http.post<Subject>('/api/subjects', { name });
  }

  updateSubject(id: number, name: string): Observable<Subject> {
    return this.http.put<Subject>(`/api/subjects/${id}`, { name });
  }

  setSubjectActive(id: number, active: boolean): Observable<Subject> {
    return this.http.post<Subject>(`/api/subjects/${id}/${active ? 'restore' : 'archive'}`, null);
  }
}

export function archivedParam(includeArchived: boolean): HttpParams {
  return includeArchived ? new HttpParams().set('includeArchived', 'true') : new HttpParams();
}
