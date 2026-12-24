import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** The student a row may repeat: one already in the centre, or an earlier row of the file. */
export interface ImportDuplicate {
  studentId: number | null;
  row: number | null;
  fullName: string;
  isActive: boolean;
  sameName: boolean;
  samePhone: boolean;
}

/** One row of the file as it would be saved; `row` is its row number in Excel. */
export interface ImportRow {
  row: number;
  fullName: string;
  grade: string | null;
  gradeId: number | null;
  phone: string | null;
  guardianName: string | null;
  guardianPhone: string | null;
  notes: string | null;
  /** Field → error codes; a row with any cannot be imported. */
  errors: Record<string, string[]>;
  duplicate: ImportDuplicate | null;
}

export interface StudentImportPreview {
  /** Names the exact file previewed; the import is refused if a different file is sent. */
  token: string;
  rows: ImportRow[];
  /** Grade names in the file that the centre does not have. */
  unknownGrades: string[];
  /** How many more students the centre's limit allows; null while unlimited. */
  room: number | null;
}

export interface StudentImportDone {
  imported: number;
}

/** The most rows and bytes one file may hold (the server refuses more). */
export const maxImportRows = 2000;
export const maxImportBytes = 1024 * 1024;

/** Adding students from a CSV file saved from Excel (managers only). */
@Injectable({ providedIn: 'root' })
export class StudentImportApi {
  private readonly http = inject(HttpClient);

  template(): Observable<HttpResponse<Blob>> {
    return this.http.get('/api/students/import/template', {
      observe: 'response',
      responseType: 'blob',
    });
  }

  preview(file: File): Observable<StudentImportPreview> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<StudentImportPreview>('/api/students/import/preview', form);
  }

  /** Saves the chosen rows of the previewed file, all of them or none. */
  import(file: File, token: string, rows: number[]): Observable<StudentImportDone> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('token', token);
    form.append('rows', rows.join(','));
    return this.http.post<StudentImportDone>('/api/students/import', form);
  }
}
