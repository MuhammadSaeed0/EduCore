import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** When the platform's last backup was taken, and whether that is more than a week ago. */
export interface BackupStatus {
  lastBackupAtUtc: string | null;
  lastBackupBy: string | null;
  overdue: boolean;
}

/** Copies of the data: the centre's own (managers) and the whole platform (super admins). */
@Injectable({ providedIn: 'root' })
export class BackupsApi {
  private readonly http = inject(HttpClient);

  /** A ZIP of the centre's own tables as CSV files. */
  centreExport(): Observable<HttpResponse<Blob>> {
    return this.http.post('/api/export', null, { observe: 'response', responseType: 'blob' });
  }

  platformBackup(): Observable<HttpResponse<Blob>> {
    return this.http.post('/api/platform/backup', null, {
      observe: 'response',
      responseType: 'blob',
    });
  }

  platformStatus(): Observable<BackupStatus> {
    return this.http.get<BackupStatus>('/api/platform/backup');
  }
}

/** The file name the server gave the download, or the fallback. */
export function downloadName(response: HttpResponse<Blob>, fallback: string): string {
  const header = response.headers.get('Content-Disposition') ?? '';
  const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(header);
  return match ? decodeURIComponent(match[1]) : fallback;
}

/** Saves a downloaded file the way a link to it would. */
export function saveFile(blob: Blob, name: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
