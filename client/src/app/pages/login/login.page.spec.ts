import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { CentreService } from '../../core/centre.service';
import { LoginPage } from './login.page';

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
