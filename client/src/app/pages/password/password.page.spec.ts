import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { type } from '../../testing/test-helpers';
import { PasswordPage } from './password.page';

describe('PasswordPage', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function fill(current: string, next: string, confirm: string) {
    const fixture = TestBed.createComponent(PasswordPage);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    type(el.querySelector<HTMLInputElement>('#current-password')!, current);
    type(el.querySelector<HTMLInputElement>('#new-password')!, next);
    type(el.querySelector<HTMLInputElement>('#confirm-password')!, confirm);
    el.querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();
    return { fixture, el };
  }

  const errorText = (el: HTMLElement, field: string, fixture: ComponentFixture<unknown>) => {
    fixture.detectChanges();
    return el.querySelector(`#${field}`)!.closest('.field')!.querySelector('.field-error')
      ?.textContent;
  };

  it('checks the confirmation before sending anything', async () => {
    const { el, fixture } = await fill('Old-pass-1', 'New-pass-2', 'New-pass-3');
    expect(errorText(el, 'confirm-password', fixture)).toBe('كلمتا المرور غير متطابقتين.');
  });

  it('changes the password and says other sessions ended', async () => {
    const { el, fixture } = await fill('Old-pass-1', 'New-pass-2', 'New-pass-2');
    const request = http.expectOne('/api/auth/password');
    expect(request.request.body).toEqual({
      currentPassword: 'Old-pass-1',
      newPassword: 'New-pass-2',
    });
    request.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    expect(el.querySelector('[role="status"]')!.textContent).toContain('تم تغيير كلمة المرور');
    expect(el.querySelector<HTMLInputElement>('#current-password')!.value).toBe('');
  });

  it('shows a wrong current password next to its field', async () => {
    const { el, fixture } = await fill('Wrong-1', 'New-pass-2', 'New-pass-2');
    http
      .expectOne('/api/auth/password')
      .flush(
        { status: 400, errors: { currentPassword: ['wrong_password'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();
    expect(errorText(el, 'current-password', fixture)).toBe('كلمة المرور الحالية غير صحيحة.');
    expect(el.querySelector('[role="status"]')).toBeNull();
  });
});
