import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { CentreService } from '../../core/centre.service';
import { LoginPage } from './login.page';
import { CentreBranding } from '../../core/branding';
import { useCentre } from '../../testing/centre';

describe('LoginPage', () => {
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function fillAndSubmit(login: string, password: string) {
    const fixture = TestBed.createComponent(LoginPage);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;

    const loginInput = el.querySelector<HTMLInputElement>('#login')!;
    const passwordInput = el.querySelector<HTMLInputElement>('#password')!;
    loginInput.value = login;
    loginInput.dispatchEvent(new Event('input'));
    passwordInput.value = password;
    passwordInput.dispatchEvent(new Event('input'));

    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
    return { fixture, el };
  }

  it('names the platform administration site on its sign-in page', async () => {
    TestBed.inject(CentreService).isPlatform.set(true);
    const fixture = TestBed.createComponent(LoginPage);
    await fixture.whenStable();
    expect((fixture.nativeElement as HTMLElement).querySelector('h1')!.textContent).toBe(
      'إدارة المنصة',
    );
  });

  async function renderWith(branding: Partial<CentreBranding>, platform = false) {
    useCentre(undefined, branding);
    TestBed.inject(CentreService).isPlatform.set(platform);
    const fixture = TestBed.createComponent(LoginPage);
    await fixture.whenStable();
    return fixture.nativeElement as HTMLElement;
  }

  it('is plain by default, with no logo', async () => {
    const el = await renderWith({});
    const page = el.querySelector('.login-page')!;
    expect(page.classList).not.toContain('accent');
    expect(page.classList).not.toContain('image');
    expect(el.querySelector('img')).toBeNull();
    expect(el.querySelector('.brand-mark')!.textContent).toBe('ن');
  });

  it('shows the logo and the colour band the centre chose', async () => {
    const el = await renderWith({ loginStyle: 2, logoUrl: '/api/centre/logo?v=1' });
    expect(el.querySelector('.login-page')!.classList).toContain('accent');
    expect(el.querySelector('img.logo')!.getAttribute('src')).toBe('/api/centre/logo?v=1');
    expect(el.querySelector('.brand-mark')).toBeNull();
    expect(el.querySelector('img.login-picture')).toBeNull();
  });

  it('shows the centre’s picture beside the form', async () => {
    const el = await renderWith({ loginStyle: 3, loginImageUrl: '/api/centre/login-image?v=5' });
    expect(el.querySelector('.login-page')!.classList).toContain('image');
    expect(el.querySelector('img.login-picture')!.getAttribute('src')).toBe(
      '/api/centre/login-image?v=5',
    );
  });

  it('ignores the picture style when there is no picture, and any look on the platform', async () => {
    let el = await renderWith({ loginStyle: 3 });
    expect(el.querySelector('.login-page')!.classList).not.toContain('image');
    expect(el.querySelector('img.login-picture')).toBeNull();

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    el = await renderWith({ loginStyle: 2, logoUrl: '/api/centre/logo?v=1' }, true);
    expect(el.querySelector('.login-page')!.classList).not.toContain('accent');
    expect(el.querySelector('img')).toBeNull();
    expect(el.querySelector('.brand-mark')).toBeNull();
  });

  describe('forgotten password', () => {
    const toggle = (el: Element) => el.querySelector<HTMLButtonElement>('button.forgot')!;
    const help = (el: Element) =>
      el.querySelector('#forgot-help')?.textContent?.replace(/\s+/g, ' ').trim();

    async function openHelp(platform: boolean) {
      const fixture = TestBed.createComponent(LoginPage);
      TestBed.inject(CentreService).isPlatform.set(platform);
      await fixture.whenStable();
      const el = fixture.nativeElement as HTMLElement;
      expect(toggle(el).textContent!.trim()).toBe('نسيت كلمة المرور؟');
      expect(toggle(el).type).toBe('button');
      expect(toggle(el).getAttribute('aria-expanded')).toBe('false');
      expect(help(el)).toBeUndefined();
      toggle(el).click();
      await fixture.whenStable();
      expect(toggle(el).getAttribute('aria-expanded')).toBe('true');
      return { fixture, el };
    }

    it('sends a centre’s staff to its manager, with the centre’s phone', async () => {
      useCentre();
      const { fixture, el } = await openHelp(false);
      expect(help(el)).toContain('مدير السنتر');
      expect(help(el)).toContain('إدارة المنصة');
      const phone = el.querySelector<HTMLAnchorElement>('#forgot-help a')!;
      expect(phone.textContent!.trim()).toBe('0221234567');
      expect(phone.getAttribute('href')).toBe('tel:0221234567');

      toggle(el).click();
      await fixture.whenStable();
      expect(help(el)).toBeUndefined();
    });

    it('leaves the phone out when the centre has none', async () => {
      useCentre();
      const centres = TestBed.inject(CentreService);
      centres.centre.update((c) => ({ ...c!, phone: null }));
      const { el } = await openHelp(false);
      expect(help(el)).toContain('مدير السنتر');
      expect(help(el)).not.toContain('رقم السنتر');
      expect(el.querySelector('#forgot-help a')).toBeNull();
    });

    it('sends a platform account to the platform’s owner', async () => {
      const { el } = await openHelp(true);
      expect(help(el)).toContain('مالك المنصة');
      expect(help(el)).not.toContain('السنتر');
    });
  });

  it('labels the field as phone number or e-mail', async () => {
    const fixture = TestBed.createComponent(LoginPage);
    await fixture.whenStable();
    const label = (fixture.nativeElement as HTMLElement).querySelector('label[for="login"]');
    expect(label?.textContent).toContain('رقم الموبايل أو البريد الإلكتروني');
  });

  it('signs in and goes to the home page', async () => {
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const { fixture } = await fillAndSubmit('01000000001', 'secret-123');

    const req = http.expectOne('/api/auth/login');
    expect(req.request.body).toEqual({ login: '01000000001', password: 'secret-123' });
    req.flush({
      id: 1,
      fullName: 'x',
      email: null,
      phone: null,
      roles: [],
      isPlatformAdmin: false,
      permissions: [],
    });
    await fixture.whenStable();

    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('shows an error and clears the password when the details are wrong', async () => {
    const { fixture, el } = await fillAndSubmit('01000000001', 'wrong-123');

    http
      .expectOne('/api/auth/login')
      .flush({ code: 'invalid_credentials' }, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.getAttribute('data-error')).toBe('invalid');
    expect(el.querySelector<HTMLInputElement>('#password')!.value).toBe('');
  });

  it('does not call the API when a field is empty', async () => {
    const { el } = await fillAndSubmit('', '');
    http.expectNone('/api/auth/login');
    expect(el.querySelector('[role="alert"]')).not.toBeNull();
  });
});
