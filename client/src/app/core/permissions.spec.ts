import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  Router,
  RouterStateSnapshot,
  UrlTree,
  provideRouter,
} from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { permissionGuard } from './auth.guard';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';
import { Permission, PermissionKey, frontDesk, permissionList } from './permissions';

function user(roles: string[], permissions: PermissionKey[]) {
  return {
    id: 1,
    fullName: 'Desk',
    email: null,
    phone: '01000000002',
    roles,
    isPlatformAdmin: false,
    permissions,
  };
}

describe('permissions', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('starts a new employee with the front-desk set', () => {
    expect([...frontDesk]).toEqual(['payments', 'attendance', 'exams', 'students']);
    expect(permissionList.map((p) => p.key)).toContain('void_receipts');
  });

  async function guard(permission: PermissionKey, roles: string[], granted: PermissionKey[]) {
    const result = TestBed.runInInjectionContext(() =>
      permissionGuard(permission)({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    ) as Observable<boolean | UrlTree>;
    const value = firstValueFrom(result);
    TestBed.inject(HttpTestingController)
      .expectOne('/api/auth/session')
      .flush({ authenticated: true, user: user(roles, granted) });
    return value;
  }

  it('lets an employee into a page their permission opens', async () => {
    expect(await guard(Permission.expenses, ['Employee'], ['expenses'])).toBe(true);
  });

  it('sends an employee without the permission to the home page', async () => {
    const result = await guard(Permission.expenses, ['Employee'], [...frontDesk]);
    expect(TestBed.inject(Router).serializeUrl(result as UrlTree)).toBe('/');
  });

  it('always lets a manager through', async () => {
    expect(await guard(Permission.auditLog, ['Manager'], [])).toBe(true);
  });

  it('reads the session again when the server refuses for a permission', async () => {
    const http = TestBed.inject(HttpTestingController);
    const auth = TestBed.inject(AuthService);
    const session = firstValueFrom(auth.session());
    http
      .expectOne('/api/auth/session')
      .flush({ authenticated: true, user: user(['Employee'], ['exams']) });
    await session;
    expect(auth.can(Permission.exams)).toBe(true);

    TestBed.inject(HttpClient)
      .put('/api/exams/1/results', {})
      .subscribe({ error: () => undefined });
    http
      .expectOne('/api/exams/1/results')
      .flush(
        { code: 'permission_denied', permission: 'exams', message: 'x' },
        { status: 403, statusText: 'Forbidden' },
      );
    http
      .expectOne('/api/auth/session')
      .flush({ authenticated: true, user: user(['Employee'], []) });

    expect(auth.can(Permission.exams)).toBe(false);
  });

  it('does not read the session again for other refusals', () => {
    TestBed.inject(HttpClient)
      .get('/api/users')
      .subscribe({ error: () => undefined });
    TestBed.inject(HttpTestingController)
      .expectOne('/api/users')
      .flush(null, { status: 403, statusText: 'Forbidden' });
    TestBed.inject(HttpTestingController).expectNone('/api/auth/session');
  });
});
