import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  NewPlatformAccount,
  PlatformAccount,
  PlatformAccountInput,
  TemporaryPassword,
} from './models';

/** The platform's own accounts (platform site, accounts with full access only). */
@Injectable({ providedIn: 'root' })
export class PlatformAccountsApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/platform/accounts';

  list(): Observable<PlatformAccount[]> {
    return this.http.get<PlatformAccount[]>(this.base);
  }

  add(input: NewPlatformAccount): Observable<PlatformAccount> {
    return this.http.post<PlatformAccount>(this.base, input);
  }

  update(id: number, input: PlatformAccountInput): Observable<PlatformAccount> {
    return this.http.put<PlatformAccount>(`${this.base}/${id}`, input);
  }

  setActive(id: number, active: boolean): Observable<PlatformAccount> {
    return this.http.put<PlatformAccount>(`${this.base}/${id}/active`, { active });
  }

  /** Makes a temporary password; the person chooses their own when they sign in with it. */
  resetPassword(id: number): Observable<TemporaryPassword> {
    return this.http.post<TemporaryPassword>(`${this.base}/${id}/password`, null);
  }

  /** Refused with `has_records` for an account that recorded something on the platform. */
  delete(id: number): Observable<PlatformAccount> {
    return this.http.delete<PlatformAccount>(`${this.base}/${id}`);
  }
}
