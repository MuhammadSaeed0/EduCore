import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { CentreService } from './core/centre.service';

describe('App', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function render(respond: (req: ReturnType<HttpTestingController['expectOne']>) => void) {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    respond(http.expectOne('/api/centre'));
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('opens the app for the centre resolved by the server and uses its name as the page title', async () => {
    const el = await render((req) =>
      req.flush({
        slug: 'alnoor',
        name: 'Alnoor Centre',
        currency: 'EGP',
        primaryHostName: 'alnoor.test',
      }),
    );

    expect(el.querySelector('router-outlet')).not.toBeNull();
    expect(TestBed.inject(CentreService).centre()?.name).toBe('Alnoor Centre');
    expect(TestBed.inject(Title).getTitle()).toBe('Alnoor Centre');
  });

  it('explains when the centre is suspended', async () => {
    const el = await render((req) =>
      req.flush({ code: 'centre_suspended' }, { status: 403, statusText: 'Forbidden' }),
    );

    expect(el.querySelector('.status')?.getAttribute('data-state')).toBe('suspended');
    expect(el.querySelector('router-outlet')).toBeNull();
  });

  it('explains when the domain is not registered', async () => {
    const el = await render((req) =>
      req.flush({ code: 'unknown_domain' }, { status: 404, statusText: 'Not Found' }),
    );

    expect(el.querySelector('.status')?.getAttribute('data-state')).toBe('unknown');
  });

  it('opens the platform administration site when the server says this is one', async () => {
    const el = await render((req) =>
      req.flush({ code: 'platform_site' }, { status: 404, statusText: 'Not Found' }),
    );
    // The platform site reads its own look, never a centre's.
    TestBed.inject(HttpTestingController)
      .expectOne('/api/platform/branding/view')
      .flush({ primaryColor: '#0e7c66' });

    expect(el.querySelector('router-outlet')).not.toBeNull();
    expect(TestBed.inject(CentreService).isPlatform()).toBe(true);
    expect(TestBed.inject(CentreService).centre()).toBeNull();
    expect(TestBed.inject(Title).getTitle()).toBe('إدارة المنصة');
  });

  it('shows an offline state when the API cannot be reached', async () => {
    const el = await render((req) => req.error(new ProgressEvent('error')));

    expect(el.querySelector('.status')?.getAttribute('data-state')).toBe('offline');
  });
});
