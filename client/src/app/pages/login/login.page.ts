import { Component, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService, LoginFailure } from '../../core/auth.service';
import { platformTitle } from '../../core/site';
import { CentreService } from '../../core/centre.service';
import { centreInitial } from '../../core/branding';

const messages: Record<LoginFailure, string> = {
  invalid: 'بيانات الدخول غير صحيحة.',
  throttled: 'محاولات كثيرة. برجاء المحاولة بعد دقيقة.',
  suspended: 'هذا السنتر موقوف حاليًا.',
  offline: 'تعذر الاتصال بالخادم. برجاء المحاولة مرة أخرى.',
};

@Component({
  selector: 'app-login-page',
  imports: [ReactiveFormsModule],
  template: `
    <div
      class="login-page"
      [class.accent]="style() === 2"
      [class.image]="style() === 3 && !!branding()?.loginImageUrl"
      [class.plain]="style() !== 2 && !(style() === 3 && branding()?.loginImageUrl)"
    >
      @if (style() === 3 && branding()?.loginImageUrl; as picture) {
        <img class="login-picture" [src]="picture" alt="" />
      }
      <form class="card login" [formGroup]="form" (ngSubmit)="submit()" novalidate>
        @if (branding()?.logoUrl; as logo) {
          <img class="logo" [src]="logo" alt="" />
        } @else if (initial(); as mark) {
          <span class="brand-mark" aria-hidden="true">{{ mark }}</span>
        }
        <h1>{{ centres.isPlatform() ? platformTitle : centres.centre()?.name }}</h1>
        <h2>تسجيل الدخول</h2>

        <label for="login">رقم الموبايل أو البريد الإلكتروني</label>
        <input id="login" formControlName="login" autocomplete="username" dir="ltr" />

        <label for="password">كلمة المرور</label>
        <input
          id="password"
          type="password"
          formControlName="password"
          autocomplete="current-password"
          dir="ltr"
        />

        @if (error(); as reason) {
          <p class="status error" role="alert" [attr.data-error]="reason">{{ messages[reason] }}</p>
        }

        <button type="submit" [disabled]="busy()">دخول</button>

        <button
          type="button"
          class="quiet forgot"
          [attr.aria-expanded]="forgot()"
          [attr.aria-controls]="forgot() ? 'forgot-help' : null"
          (click)="forgot.set(!forgot())"
        >
          نسيت كلمة المرور؟
        </button>
        @if (forgot()) {
          <div id="forgot-help" class="status">
            @if (centres.isPlatform()) {
              <p>
                اطلب كلمة مرور مؤقتة من مالك المنصة أو من حساب له صلاحية كاملة. بعد الدخول بها تختار
                كلمة مرور خاصة بك.
              </p>
            } @else {
              <p>اطلب كلمة مرور مؤقتة من مدير السنتر. بعد الدخول بها تختار كلمة مرور خاصة بك.</p>
              @if (centres.centre()?.phone; as phone) {
                <p>
                  رقم السنتر: <a [href]="'tel:' + phone" dir="ltr">{{ phone }}</a>
                </p>
              }
              <p>لو أنت المدير، اطلبها من المدير الماستر أو من إدارة المنصة.</p>
            }
          </div>
        }
      </form>
    </div>
  `,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly centres = inject(CentreService);

  protected readonly messages = messages;
  /** The centre's look; none on the platform site. */
  protected readonly branding = computed(() =>
    this.centres.isPlatform() ? null : (this.centres.centre()?.branding ?? null),
  );
  protected readonly style = computed(() => this.branding()?.loginStyle ?? 1);
  protected readonly platformTitle = platformTitle;
  /** The centre's first letter, shown when it has no logo (not on the platform site). */
  protected readonly initial = computed(() => {
    const name = this.centres.isPlatform() ? null : this.centres.centre()?.name;
    return name ? centreInitial(name) : null;
  });
  protected readonly busy = signal(false);
  /** Whether the help for a forgotten password is open: there is no e-mail or SMS to reset it with. */
  protected readonly forgot = signal(false);
  protected readonly error = signal<LoginFailure | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({
    login: ['', Validators.required],
    password: ['', Validators.required],
  });

  submit(): void {
    if (this.busy()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set('invalid');
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    const { login, password } = this.form.getRawValue();

    this.auth.login(login, password).subscribe((result) => {
      this.busy.set(false);
      if (result.ok) {
        void this.router.navigateByUrl('/');
      } else {
        this.error.set(result.reason);
        this.form.controls.password.reset();
      }
    });
  }
}
