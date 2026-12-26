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
import {
  authGuard,
  guestGuard,
  newPasswordGuard,
  platformEditorGuard,
  platformSuperAdminGuard,
} from './auth.guard';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

describe('auth guards and interceptor', () => {
  let http: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => http.verify());

  function run(guard: typeof authGuard): Promise<boolean | UrlTree> {
    const result = TestBed.runInInjectionContext(() =>
      guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    ) as Observable<boolean | UrlTree>;
    const value = firstValueFrom(result);
    http.expectOne('/api/auth/session').flush(session);
    return value;
  }

  let session: { authenticated: boolean; user: unknown };

  it('sends visitors who are not signed in to the sign-in page', async () => {
    session = { authenticated: false, user: null };
    const result = await run(authGuard);
    expect(router.serializeUrl(result as UrlTree)).toBe('/login');
  });

  it('lets signed-in users through', async () => {
    session = { authenticated: true, user: { id: 1, roles: [] } };
    expect(await run(authGuard)).toBe(true);
  });

  it('sends someone with a temporary password to choose their own first', async () => {
    session = { authenticated: true, user: { id: 1, roles: [], mustChangePassword: true } };
    const result = await run(authGuard);
    expect(router.serializeUrl(result as UrlTree)).toBe('/new-password');
  });

  it('opens the page for choosing a password only to someone who must', async () => {
    session = { authenticated: true, user: { id: 1, roles: [], mustChangePassword: true } };
    expect(await run(newPasswordGuard)).toBe(true);
  });

  it.each([
    [{ authenticated: false, user: null }, '/login'],
    [{ authenticated: true, user: { id: 1, roles: [], mustChangePassword: false } }, '/'],
  ])('sends %j away from the page for choosing a password', async (value, to) => {
    session = value;
    const result = await run(newPasswordGuard);
    expect(router.serializeUrl(result as UrlTree)).toBe(to);
  });

  it('opens the platform settings to the platform owner only', async () => {
    session = {
      authenticated: true,
      user: { id: 1, roles: ['PlatformAdmin', 'PlatformSuperAdmin'] },
    };
    expect(await run(platformSuperAdminGuard)).toBe(true);
  });

  it.each([
    [['PlatformAdmin']],
    [['PlatformAdmin', 'PlatformViewer']],
    [['Manager']],
    [['Employee']],
  ])('sends %j away from the platform settings', async (roles: string[]) => {
    session = { authenticated: true, user: { id: 1, roles } };
    const result = await run(platformSuperAdminGuard);
    expect(router.serializeUrl(result as UrlTree)).toBe('/centres');
  });

  it.each([[['PlatformAdmin']], [['PlatformAdmin', 'PlatformSuperAdmin']]])(
    'lets %j open the pages that change things, such as a new centre',
    async (roles: string[]) => {
      session = { authenticated: true, user: { id: 1, roles } };
      expect(await run(platformEditorGuard)).toBe(true);
    },
  );

  it('sends a view-only account back to the centres from the pages that change things', async () => {
    session = { authenticated: true, user: { id: 1, roles: ['PlatformAdmin', 'PlatformViewer'] } };
    const result = await run(platformEditorGuard);
    expect(router.serializeUrl(result as UrlTree)).toBe('/centres');
  });

  it('sends signed-in users away from the sign-in page', async () => {
    session = { authenticated: true, user: { id: 1, roles: [] } };
    const result = await run(guestGuard);
    expect(router.serializeUrl(result as UrlTree)).toBe('/');
  });

  it('forgets the user and goes to sign-in when the API answers 401', async () => {
    const auth = TestBed.inject(AuthService);
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

    const request = firstValueFrom(TestBed.inject(HttpClient).get('/api/users')).catch(() => null);
    http.expectOne('/api/users').flush(null, { status: 401, statusText: 'Unauthorized' });
    await request;

    expect(auth.user()).toBeNull();
    expect(navigate).toHaveBeenCalledWith('/login');
  });

  it('goes to choose a password when the API says the one in use is temporary', async () => {
    const auth = TestBed.inject(AuthService);
    session = { authenticated: true, user: { id: 1, roles: [], mustChangePassword: false } };
    await run(authGuard);
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

    const request = firstValueFrom(TestBed.inject(HttpClient).get('/api/users')).catch(() => null);
    http
      .expectOne('/api/users')
      .flush({ code: 'must_change_password' }, { status: 403, statusText: 'Forbidden' });
    await request;

    // The guards see it too, so nothing sends the person back.
    expect(auth.user()!.mustChangePassword).toBe(true);
    expect((await firstValueFrom(auth.session()))!.mustChangePassword).toBe(true);
    expect(navigate).toHaveBeenCalledWith('/new-password');
  });

  it('does not redirect when the sign-in request itself is rejected', async () => {
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);

    const request = firstValueFrom(TestBed.inject(HttpClient).post('/api/auth/login', {})).catch(
      () => null,
    );
    http.expectOne('/api/auth/login').flush(null, { status: 401, statusText: 'Unauthorized' });
    await request;

    expect(navigate).not.toHaveBeenCalled();
  });
});
