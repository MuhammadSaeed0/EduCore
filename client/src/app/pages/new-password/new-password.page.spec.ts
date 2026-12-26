import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { routes } from '../../app.routes';
import { newPasswordGuard } from '../../core/auth.guard';
import { AuthService } from '../../core/auth.service';
import { signInAs, type } from '../../testing/test-helpers';
import { NewPasswordPage } from './new-password.page';

describe('NewPasswordPage', () => {
  let http: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
  });

  afterEach(() => http.verify());

  async function open() {
    await signInAs('Employee');
    auth.setMustChangePassword(true);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
    const fixture = TestBed.createComponent(NewPasswordPage);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const submit = async (current: string, next: string) => {
      type(el.querySelector<HTMLInputElement>('#current-password')!, current);
      type(el.querySelector<HTMLInputElement>('#new-password')!, next);
      type(el.querySelector<HTMLInputElement>('#confirm-password')!, next);
      el.querySelector('form')!.dispatchEvent(new Event('submit'));
      await fixture.whenStable();
    };
    return { fixture, el, navigate, submit };
  }

  it('says why, and asks for the temporary password and a new one', async () => {
    const { el } = await open();
    expect(el.querySelector('h1')!.textContent).toContain('اختر كلمة مرور جديدة');
    expect(el.querySelector('label[for="current-password"]')!.textContent).toBe(
      'كلمة المرور المؤقتة',
    );
    expect(el.textContent).toContain('مؤقتة');
  });

  it('goes on to the site once the new password is saved', async () => {
    const { fixture, navigate, submit } = await open();
    await submit('abcd-2345-efgh', 'My-own-pass-1');
    const request = http.expectOne('/api/auth/password');
    expect(request.request.body).toEqual({
      currentPassword: 'abcd-2345-efgh',
      newPassword: 'My-own-pass-1',
    });
    expect(navigate).not.toHaveBeenCalled();
    request.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    expect(auth.user()!.mustChangePassword).toBe(false);
    expect(navigate).toHaveBeenCalledWith('/');
  });

  it('stays when the new password is the temporary one', async () => {
    const { fixture, el, navigate, submit } = await open();
    await submit('abcd-2345-efgh', 'abcd-2345-efgh');
    http
      .expectOne('/api/auth/password')
      .flush(
        { status: 400, errors: { newPassword: ['same_password'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();
    expect(el.querySelector('.field-error')!.textContent).toContain('مختلفة');
    expect(auth.user()!.mustChangePassword).toBe(true);
    expect(navigate).not.toHaveBeenCalled();
  });

  it('lets the person sign out instead', async () => {
    const { fixture, el, navigate } = await open();
    el.querySelector<HTMLButtonElement>('button.sign-out')!.click();
    http.expectOne('/api/auth/logout').flush(null);
    await fixture.whenStable();
    expect(auth.user()).toBeNull();
    expect(navigate).toHaveBeenCalledWith('/login');
  });

  it('has its own address on every site, outside the site’s frame', () => {
    const index = routes.findIndex((r) => r.path === 'new-password');
    expect(routes[index].canActivate).toEqual([newPasswordGuard]);
    expect(routes[index].canMatch).toBeUndefined();
    expect(index).toBeLessThan(routes.findIndex((r) => r.path === ''));
  });
});
