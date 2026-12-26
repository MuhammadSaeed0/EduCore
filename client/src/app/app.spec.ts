import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ApplicationRef } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Title } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { App } from './app';
import { CentreService } from './core/centre.service';
import { PageReload } from './core/page-reload';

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

    expect(el.querySelector('[data-state]')?.getAttribute('data-state')).toBe('offline');
    expect(el.textContent).toContain('لا يوجد اتصال بالإنترنت');
    expect(el.querySelector('router-outlet')).toBeNull();
  });

  it('says the site itself is unavailable when it answers with an error, e.g. while updating', async () => {
    const el = await render((req) =>
      req.flush('', { status: 503, statusText: 'Service Unavailable' }),
    );

    expect(el.querySelector('[data-state]')?.getAttribute('data-state')).toBe('unavailable');
    expect(el.textContent).not.toContain('لا يوجد اتصال بالإنترنت');
  });

  it('tries again on request, and opens the same page afresh once the centre answers', async () => {
    const open = vi.spyOn(TestBed.inject(PageReload), 'open').mockImplementation(() => undefined);
    const el = await render((req) => req.error(new ProgressEvent('error')));
    const retry = () =>
      Array.from(el.querySelectorAll('button')).find((b) =>
        b.textContent!.includes('حاول مرة أخرى'),
      )!;

    retry().click();
    // One request at a time, however often it is pressed.
    retry().click();
    http.expectOne('/api/centre').error(new ProgressEvent('error'));
    await TestBed.inject(ApplicationRef).whenStable();
    expect(el.querySelector('[data-state]')?.getAttribute('data-state')).toBe('offline');
    expect(open).not.toHaveBeenCalled();

    // The connection coming back is reason enough to try.
    window.dispatchEvent(new Event('online'));
    http.expectOne('/api/centre').flush({ slug: 'alnoor', name: 'Alnoor Centre' });
    expect(open).toHaveBeenCalledWith(location.pathname + location.search);
  });

  it('names the installed app after the centre', async () => {
    const meta = document.createElement('meta');
    meta.name = 'apple-mobile-web-app-title';
    document.head.append(meta);
    await render((req) => req.flush({ slug: 'alnoor', name: 'سنتر النور', currency: 'EGP' }));
    expect(meta.content).toBe('سنتر النور');
    meta.remove();
  });
});
