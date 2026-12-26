import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { PasswordFormComponent } from '../password/password-form';

/**
 * Where someone who signed in with a password another person gave them chooses their own. The API
 * refuses everything else until they do, so the page stands alone, without the site's menu.
 */
@Component({
  selector: 'app-new-password-page',
  imports: [PasswordFormComponent],
  template: `
    <div class="login-page plain">
      <main class="card login">
        <h1>اختر كلمة مرور جديدة</h1>
        <p class="muted">
          دخلت بكلمة مرور مؤقتة يعرفها من أعطاها لك. اختر كلمة مرور خاصة بك لتكمل إلى الموقع.
        </p>
        <app-password-form
          currentLabel="كلمة المرور المؤقتة"
          [framed]="false"
          (changed)="finish()"
        />
        <button type="button" class="quiet sign-out" (click)="signOut()">تسجيل الخروج</button>
      </main>
    </div>
  `,
})
export class NewPasswordPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected finish(): void {
    this.auth.setMustChangePassword(false);
    void this.router.navigateByUrl('/');
  }

  protected signOut(): void {
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }
}
