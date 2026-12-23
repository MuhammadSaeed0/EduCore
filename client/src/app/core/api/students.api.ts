import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  PagedResult,
  SimilarStudent,
  Student,
  StudentInput,
  StudentListItem,
  StudentMonthlyReport,
  StudentQuery,
} from './models';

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

  /** Students who may be the same person as a new one (at most five). */
  similar(fullName: string, phone: string | null): Observable<SimilarStudent[]> {
    let params = new HttpParams().set('fullName', fullName);
    if (phone) {
      params = params.set('phone', phone);
    }
    return this.http.get<SimilarStudent[]>('/api/students/similar', { params });
  }

  create(input: StudentInput): Observable<Student> {
    return this.http.post<Student>('/api/students', input);
  }

  update(id: number, input: StudentInput): Observable<Student> {
    return this.http.put<Student>(`/api/students/${id}`, input);
  }

  /** The month ("yyyy-MM") for the guardian: attendance, exams and money. */
  monthlyReport(id: number, month: string): Observable<StudentMonthlyReport> {
    return this.http.get<StudentMonthlyReport>(`/api/students/${id}/monthly-report`, {
      params: { month },
    });
  }

  setActive(id: number, active: boolean): Observable<Student> {
    return this.http.post<Student>(`/api/students/${id}/${active ? 'restore' : 'archive'}`, null);
  }
}
