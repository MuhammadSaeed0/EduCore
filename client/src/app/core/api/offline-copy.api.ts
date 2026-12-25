import { HttpClient, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { OfflinePublicKey, SealedKey, SealedKeyInput } from '../offline-licence';

/** The seller's key as it is kept: sealed, with who kept it and when. */
export interface OfflineKey extends SealedKey {
  updatedAtUtc: string;
  updatedBy: string;
}

/** The file customers get, without its bytes. */
export interface OfflinePackage {
  fileName: string;
  size: number;
  sha256: string;
  uploadedAtUtc: string;
  uploadedBy: string;
}

export interface OfflineOverview {
  publicKey: OfflinePublicKey;
  key: OfflineKey | null;
  package: OfflinePackage | null;
}

/** An activation code that was made, as the server read it from the code itself. */
export interface OfflineCode {
  id: number;
  name: string;
  device: string | null;
  issuedOn: string;
  expiresOn: string | null;
  note: string | null;
  code: string;
  createdAtUtc: string;
  createdBy: string;
}

export interface OfflineCodeList {
  /** Newest first. */
  codes: OfflineCode[];
  total: number;
}

/** A line of the log the seller's local tools keep. */
export interface OfflineLogLine {
  code: string | null;
  note: string | null;
  at: string | null;
}

export interface OfflineImportResult {
  added: number;
  known: number;
  refused: number;
}

/** The offline copy sold to customers (platform site, accounts with full access only). */
@Injectable({ providedIn: 'root' })
export class OfflineCopyApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/platform/offline';

  overview(): Observable<OfflineOverview> {
    return this.http.get<OfflineOverview>(this.base);
  }

  setKey(input: SealedKeyInput): Observable<OfflineOverview> {
    return this.http.put<OfflineOverview>(`${this.base}/key`, input);
  }

  removeKey(): Observable<OfflineOverview> {
    return this.http.delete<OfflineOverview>(`${this.base}/key`);
  }

  codes(): Observable<OfflineCodeList> {
    return this.http.get<OfflineCodeList>(`${this.base}/codes`);
  }

  addCode(code: string, note: string | null): Observable<OfflineCode> {
    return this.http.post<OfflineCode>(`${this.base}/codes`, { code, note });
  }

  importCodes(codes: OfflineLogLine[]): Observable<OfflineImportResult> {
    return this.http.post<OfflineImportResult>(`${this.base}/codes/import`, { codes });
  }

  download(): Observable<HttpResponse<Blob>> {
    return this.http.get(`${this.base}/package`, { observe: 'response', responseType: 'blob' });
  }

  upload(file: File): Observable<OfflineOverview> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.put<OfflineOverview>(`${this.base}/package`, form);
  }
}
