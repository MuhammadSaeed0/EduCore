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
import { useCentre } from '../testing/centre';
import { CentreService } from './centre.service';
import { Feature, featureGuard } from './features';

describe('features', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  function run(...keys: string[]): Promise<boolean | UrlTree> {
    const result = TestBed.runInInjectionContext(() =>
      featureGuard(...keys)({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
    ) as Observable<boolean | UrlTree>;
    return firstValueFrom(result);
  }

  const url = (value: boolean | UrlTree) => TestBed.inject(Router).serializeUrl(value as UrlTree);

  it('opens a route when all its features are on', async () => {
    useCentre([Feature.billing, Feature.monthlyReport]);
    expect(await run(Feature.billing, Feature.monthlyReport)).toBe(true);
  });

  it('sends the user home when any of the features is off', async () => {
    useCentre([Feature.billing]);
    expect(url(await run(Feature.billing, Feature.monthlyReport))).toBe('/');
  });

  it('waits for the centre on a fresh page, then decides', async () => {
    const decision = run(Feature.attendance);
    http.expectOne('/api/centre').flush({
      slug: 'alnoor',
      name: 'سنتر النور',
      currency: 'EGP',
      primaryHostName: null,
      features: [Feature.billing],
    });
    expect(url(await decision)).toBe('/');
  });

  it('sends the user home when the centre cannot be loaded', async () => {
    const decision = run(Feature.attendance);
    http.expectOne('/api/centre').flush(null, { status: 500, statusText: 'Server Error' });
    expect(url(await decision)).toBe('/');
  });

  it('reads the features again after a refresh', async () => {
    const centres = TestBed.inject(CentreService);
    useCentre([]);
    expect(centres.hasFeature(Feature.attendance)).toBe(false);
    const refreshed = firstValueFrom(centres.refresh());
    http.expectOne('/api/centre').flush({
      slug: 'alnoor',
      name: 'سنتر النور',
      currency: 'EGP',
      primaryHostName: null,
      features: [Feature.attendance],
    });
    await refreshed;
    expect(centres.hasFeature(Feature.attendance)).toBe(true);
  });
});
