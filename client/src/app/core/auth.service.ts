import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, catchError, map, of, shareReplay, tap } from 'rxjs';

export interface CurrentUser {
  id: number;
  fullName: string;
  email: string | null;
  phone: string | null;
  roles: string[];
  isPlatformAdmin: boolean;
}

interface SessionResponse {
  authenticated: boolean;
  user: CurrentUser | null;
}

export type LoginFailure = 'invalid' | 'throttled' | 'suspended' | 'offline';

export type LoginResult = { ok: true; user: CurrentUser } | { ok: false; reason: LoginFailure };

/**
 * Sign-in state for the current domain. The server owns the session (an HttpOnly cookie);
 * this service only mirrors it for the UI. Authorization is always enforced by the API.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly current = signal<CurrentUser | null>(null);
  private session$: Observable<CurrentUser | null> | null = null;

  readonly user = this.current.asReadonly();
  readonly isManager = computed(() => this.current()?.roles.includes('Manager') ?? false);
  /** May change the platform's own settings. Other platform admins are operators. */
  readonly isPlatformSuperAdmin = computed(
    () => this.current()?.roles.includes('PlatformSuperAdmin') ?? false,
  );

  /** Loads the session once; also makes the server issue the XSRF-TOKEN cookie. */
  session(): Observable<CurrentUser | null> {
    this.session$ ??= this.http.get<SessionResponse>('/api/auth/session').pipe(
      map((response) => (response.authenticated ? response.user : null)),
      catchError(() => of(null)),
      tap((user) => this.current.set(user)),
      shareReplay(1),
    );
    return this.session$;
  }

  login(login: string, password: string): Observable<LoginResult> {
    return this.http.post<CurrentUser>('/api/auth/login', { login, password }).pipe(
      tap((user) => this.setUser(user)),
      map((user): LoginResult => ({ ok: true, user })),
      catchError((error: HttpErrorResponse) =>
        of<LoginResult>({ ok: false, reason: failureReason(error) }),
      ),
    );
  }

  logout(): Observable<void> {
    return this.http.post<void>('/api/auth/logout', null).pipe(
      catchError(() => of(undefined)),
      tap(() => this.signedOut()),
      map(() => undefined),
    );
  }

  /** Forgets the local user, e.g. after the server answered 401. */
  signedOut(): void {
    this.setUser(null);
  }

  private setUser(user: CurrentUser | null): void {
    this.current.set(user);
    this.session$ = of(user);
  }
}

function failureReason(error: HttpErrorResponse): LoginFailure {
  switch (error.status) {
    case 401:
      return 'invalid';
    case 429:
      return 'throttled';
    case 403:
      return 'suspended';
    default:
      return 'offline';
  }
}
