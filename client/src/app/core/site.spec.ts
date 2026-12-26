import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { CentreService } from './centre.service';
import { isPrivateLink, siteMatch } from './site';

@Component({ selector: 'app-centre-stub', template: '<p id="page">centre</p>' })
class CentreStub {}

@Component({ selector: 'app-platform-stub', template: '<p id="page">platform</p>' })
class PlatformStub {}

describe('siteMatch', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([
          { path: '', canMatch: [siteMatch('platform')], component: PlatformStub },
          { path: '', canMatch: [siteMatch('centre')], component: CentreStub },
        ]),
        provideHttpClient(),
        provideHttpClientTesting(),
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function open(respond: (req: ReturnType<HttpTestingController['expectOne']>) => void) {
    // The app root loads the centre first; the routes then read the shared answer.
    TestBed.inject(CentreService).current().subscribe();
    respond(http.expectOne('/api/centre'));
    const harness = await RouterTestingHarness.create('/');
    return harness.routeNativeElement!.querySelector('#page')!.textContent;
  }

  it('loads only platform pages on the platform site', async () => {
    expect(
      await open((req) =>
        req.flush({ code: 'platform_site' }, { status: 404, statusText: 'Not Found' }),
      ),
    ).toBe('platform');
  });

  it('loads only centre pages on a centre site', async () => {
    expect(
      await open((req) =>
        req.flush({
          slug: 'alnoor',
          name: 'سنتر النور',
          currency: 'EGP',
          primaryHostName: null,
          features: [],
        }),
      ),
    ).toBe('centre');
  });
});

describe('isPrivateLink', () => {
  it.each([
    ['/r/AbC123', true],
    ['/', false],
    ['/reports', false],
    ['/students/5', false],
  ])('%s → %s', (path, expected) => {
    // A guardian's report link is not something to install or to keep on the device.
    expect(isPrivateLink(path)).toBe(expected);
  });
});
