import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, catchError, map, of, shareReplay, tap } from 'rxjs';
import { PermissionKey } from './permissions';

export interface CurrentUser {
  id: number;
  fullName: string;
  email: string | null;
  phone: string | null;
  roles: string[];
  isPlatformAdmin: boolean;
  /** What the person may do; every key for a manager. For the screen only: the API checks each request. */
  permissions: string[];
  /** For a centre manager: the owner, a master manager or an ordinary one. */
  managerLevel?: 'owner' | 'master' | 'manager' | null;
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
  /** The centre's owner: makes managers masters, and nobody changes their account. */
  readonly isOwner = computed(() => this.isManager() && this.current()?.managerLevel === 'owner');
  /** The owner or a master manager: adds and changes managers too. */
  readonly isMaster = computed(
    () =>
      this.isManager() &&
      (this.current()?.managerLevel === 'owner' || this.current()?.managerLevel === 'master'),
  );
  /**
   * A teacher's own account: sees only their groups, through `/api/teacher`, with the teacher menu.
   * The API checks every request is about one of this teacher's groups.
   */
  readonly isTeacher = computed(() => this.current()?.roles.includes('Teacher') ?? false);
  /** Where the attendance, exam and group calls go: the teacher's own API for a teacher. */
  readonly apiBase = computed(() => (this.isTeacher() ? '/api/teacher' : '/api'));
  /** May change the platform's own settings. Other platform admins are operators. */
  readonly isPlatformSuperAdmin = computed(
    () => this.current()?.roles.includes('PlatformSuperAdmin') ?? false,
  );

  /**
   * Whether the signed-in person may do this. Managers may do everything. Reading the signal makes
   * templates and computed values follow a change (see {@link refresh}).
   */
  can(permission: PermissionKey): boolean {
    const user = this.current();
    return !!user && (user.roles.includes('Manager') || user.permissions.includes(permission));
  }

  /**
   * Reads the session again, e.g. after the server refused a request for a permission the screen
   * thought the person had: a manager changed it, and the menu and buttons should follow.
   */
  refresh(): void {
    this.http
      .get<SessionResponse>('/api/auth/session')
      .pipe(catchError(() => of(null)))
      .subscribe((response) => {
        if (response) {
          this.setUser(response.authenticated ? response.user : null);
        }
      });
  }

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
