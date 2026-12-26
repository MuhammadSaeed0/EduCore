import { Component } from '@angular/core';
import { PasswordFormComponent } from './password-form';

/** Change one's own password. Other sessions of the user end; this one stays signed in. */
@Component({
  selector: 'app-password-page',
  imports: [PasswordFormComponent],
  template: `
    <h1>تغيير كلمة المرور</h1>
    <app-password-form />
  `,
})
export class PasswordPage {}
