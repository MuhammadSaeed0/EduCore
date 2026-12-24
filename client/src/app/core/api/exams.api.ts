import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { toWesternDigits } from '../../shared/format';
import { PagedResult } from './models';
import { AuthService } from '../auth.service';

export const examTitleMaxLength = 100;
export const examMaxScoreLimit = 1000;

/** An exam with how it went; the average is over the students who sat it. */
export interface ExamSummary {
  id: number;
  groupId: number;
  groupName: string;
  title: string;
  heldOn: string;
  maxScore: number;
  sat: number;
  absent: number;
  average: number | null;
}

/** A student who can have a result; neither a score nor an absence means none yet. */
export interface ExamSheetRow {
  studentId: number;
  studentName: string;
  score: number | null;
  isAbsent: boolean;
}

export interface ExamSheet {
  id: number;
  groupId: number;
  groupName: string;
  title: string;
  heldOn: string;
  maxScore: number;
  students: ExamSheetRow[];
}

export interface ExamInput {
  groupId: number | null;
  title: string;
  heldOn: string;
  maxScore: number | null;
}

export interface ExamResultInput {
  studentId: number;
  score: number | null;
  isAbsent: boolean;
}

export interface StudentExamItem {
  examId: number;
  groupId: number;
  groupName: string;
  title: string;
  heldOn: string;
  maxScore: number;
  score: number | null;
  isAbsent: boolean;
}

const scoreFormat = new Intl.NumberFormat('ar-EG-u-nu-latn', {
  minimumFractionDigits: 0,
  maximumFractionDigits: 2,
});

/** 18.5 → "18.5" */
export function formatScore(value: number): string {
  return scoreFormat.format(value);
}

/** A mark as typed ("18.5", "١٨٫٥") → the number, or null when not a mark with up to two decimals. */
export function parseScore(text: string): number | null {
  const normalized = toWesternDigits(text).trim().replace('٫', '.');
  return /^\d+(\.\d{1,2})?$/.test(normalized) ? Number(normalized) : null;
}

/** Exams per group and their results (dates are "yyyy-MM-dd"). */
@Injectable({ providedIn: 'root' })
export class ExamsApi {
  private readonly http = inject(HttpClient);
  /** A teacher's exams go through `/api/teacher` (their own groups only). */
  private readonly base = inject(AuthService).apiBase;

  list(groupId: number | null = null): Observable<PagedResult<ExamSummary>> {
    let params = new HttpParams().set('pageSize', '200');
    if (groupId !== null) {
      params = params.set('groupId', String(groupId));
    }
    return this.http.get<PagedResult<ExamSummary>>(`${this.base()}/exams`, { params });
  }

  get(id: number): Observable<ExamSheet> {
    return this.http.get<ExamSheet>(`${this.base()}/exams/${id}`);
  }

  create(input: ExamInput): Observable<ExamSheet> {
    return this.http.post<ExamSheet>(`${this.base()}/exams`, input);
  }

  update(id: number, input: ExamInput): Observable<ExamSheet> {
    return this.http.put<ExamSheet>(`${this.base()}/exams/${id}`, input);
  }

  delete(id: number): Observable<void> {
    return this.http.delete<void>(`/api/exams/${id}`);
  }

  saveResults(id: number, results: ExamResultInput[]): Observable<ExamSheet> {
    return this.http.put<ExamSheet>(`${this.base()}/exams/${id}/results`, { results });
  }

  forStudent(studentId: number): Observable<StudentExamItem[]> {
    return this.http.get<StudentExamItem[]>(`/api/students/${studentId}/exams`);
  }
}
