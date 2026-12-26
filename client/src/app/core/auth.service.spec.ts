import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { AuthService, CurrentUser, LoginResult } from './auth.service';

const manager: CurrentUser = {
  id: 7,
  fullName: 'Alnoor Manager',
  email: 'manager@alnoor.test',
  phone: '01000000001',
  roles: ['Manager'],
  isPlatformAdmin: false,
  permissions: [],
};

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('loads the session once and shares it', async () => {
    const first = firstValueFrom(auth.session());
    const second = firstValueFrom(auth.session());
    http.expectOne('/api/auth/session').flush({ authenticated: true, user: manager });

    expect(await first).toEqual(manager);
    expect(await second).toEqual(manager);
    expect(auth.user()).toEqual(manager);
    expect(auth.isManager()).toBe(true);
  });

  it('remembers that the person chose their own password', async () => {
    const session = firstValueFrom(auth.session());
    http
      .expectOne('/api/auth/session')
      .flush({ authenticated: true, user: { ...manager, mustChangePassword: true } });
    await session;

    auth.setMustChangePassword(false);

    expect(auth.user()).toEqual({ ...manager, mustChangePassword: false });
    expect((await firstValueFrom(auth.session()))!.mustChangePassword).toBe(false);
  });

  it.each([
    ['owner', ['PlatformAdmin', 'PlatformSuperAdmin'], true, true, false],
    ['full', ['PlatformAdmin', 'PlatformSuperAdmin'], true, false, false],
    ['centres', ['PlatformAdmin'], false, false, false],
    ['viewer', ['PlatformAdmin', 'PlatformViewer'], false, false, true],
  ] as const)(
    'reads a platform account at the %s level',
    async (level, roles, superAdmin, owner, viewer) => {
      const session = firstValueFrom(auth.session());
      http.expectOne('/api/auth/session').flush({
        authenticated: true,
        user: { ...manager, roles, isPlatformAdmin: true, platformLevel: level },
      });
      await session;
      expect(auth.isPlatformSuperAdmin()).toBe(superAdmin);
      expect(auth.isPlatformOwner()).toBe(owner);
      expect(auth.isPlatformViewer()).toBe(viewer);
    },
  );

  it('treats a failed session request as signed out', async () => {
    const session = firstValueFrom(auth.session());
    http.expectOne('/api/auth/session').flush(null, { status: 500, statusText: 'Error' });

    expect(await session).toBeNull();
    expect(auth.user()).toBeNull();
  });

  it('signs in and remembers the user', async () => {
    const result = firstValueFrom(auth.login('01000000001', 'secret-123'));
    const req = http.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ login: '01000000001', password: 'secret-123' });
    req.flush(manager);

    expect(await result).toEqual({ ok: true, user: manager });
    expect(auth.user()).toEqual(manager);
    expect(await firstValueFrom(auth.session())).toEqual(manager);
  });

  const failures: [number, LoginResult][] = [
    [401, { ok: false, reason: 'invalid' }],
    [429, { ok: false, reason: 'throttled' }],
    [403, { ok: false, reason: 'suspended' }],
    [0, { ok: false, reason: 'offline' }],
  ];

  for (const [status, expected] of failures) {
    it(`maps a ${status} sign-in answer to "${expected.ok ? '' : expected.reason}"`, async () => {
      const result = firstValueFrom(auth.login('x', 'y'));
      const req = http.expectOne('/api/auth/login');
      if (status === 0) {
        req.error(new ProgressEvent('error'));
      } else {
        req.flush({ code: 'x' }, { status, statusText: 'Error' });
      }

      expect(await result).toEqual(expected);
      expect(auth.user()).toBeNull();
    });
  }

  it('signs out locally even if the server call fails', async () => {
    const login = firstValueFrom(auth.login('x', 'y'));
    http.expectOne('/api/auth/login').flush(manager);
    await login;

    const logout = firstValueFrom(auth.logout());
    http.expectOne('/api/auth/logout').flush(null, { status: 400, statusText: 'Bad Request' });
    await logout;

    expect(auth.user()).toBeNull();
    expect(await firstValueFrom(auth.session())).toBeNull();
  });
});
