import { provideHttpClient } from '@angular/common/http';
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
import { managerGuard } from './auth.guard';

describe('managerGuard', () => {
  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
  });

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  async function run(roles: string[] | null): Promise<boolean | UrlTree> {
    const result = TestBed.runInInjectionContext(() =>
      managerGuard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    ) as Observable<boolean | UrlTree>;
    const value = firstValueFrom(result);
    TestBed.inject(HttpTestingController)
      .expectOne('/api/auth/session')
      .flush(
        roles
          ? { authenticated: true, user: { id: 1, roles } }
          : { authenticated: false, user: null },
      );
    return value;
  }

  it('lets managers through', async () => {
    expect(await run(['Manager'])).toBe(true);
  });

  it('sends employees and visitors to the home page', async () => {
    const router = TestBed.inject(Router);
    expect(router.serializeUrl((await run(['Employee'])) as UrlTree)).toBe('/');
  });

  it('sends visitors who are not signed in to the home page', async () => {
    const router = TestBed.inject(Router);
    expect(router.serializeUrl((await run(null)) as UrlTree)).toBe('/');
  });
});
