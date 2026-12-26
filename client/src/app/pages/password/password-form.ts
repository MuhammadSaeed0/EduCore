import { Component, inject, input, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { AccountApi } from '../../core/api/account.api';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';

/** The current password and a new one, twice. Other sessions of the user end; this one stays signed in. */
@Component({
  selector: 'app-password-form',
  imports: [ReactiveFormsModule, FieldErrorsComponent],
  template: `
    <form [class.card]="framed()" [formGroup]="form" (ngSubmit)="save()" novalidate>
      <div class="field">
        <label for="current-password">{{ currentLabel() }}</label>
        <input
          id="current-password"
          type="password"
          formControlName="currentPassword"
          autocomplete="current-password"
          dir="ltr"
        />
        <app-field-errors [errors]="errors()" field="currentPassword" />
      </div>
      <div class="field">
        <label for="new-password">كلمة المرور الجديدة</label>
        <input
          id="new-password"
          type="password"
          formControlName="newPassword"
          autocomplete="new-password"
          dir="ltr"
        />
        <p class="muted">8 أحرف على الأقل، منها رقم واحد على الأقل.</p>
        <app-field-errors [errors]="errors()" field="newPassword" />
      </div>
      <div class="field">
        <label for="confirm-password">تأكيد كلمة المرور الجديدة</label>
        <input
          id="confirm-password"
          type="password"
          formControlName="confirmPassword"
          autocomplete="new-password"
          dir="ltr"
        />
        <app-field-errors [errors]="errors()" field="confirmPassword" />
      </div>

      @if (general(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (done()) {
        <p class="status success" role="status">
          تم تغيير كلمة المرور. تم إنهاء جلساتك على الأجهزة الأخرى.
        </p>
      }

      <div class="actions">
        <button type="submit" [disabled]="busy()">حفظ</button>
      </div>
    </form>
  `,
})
export class PasswordFormComponent {
  private readonly api = inject(AccountApi);

  readonly currentLabel = input('كلمة المرور الحالية');
  /** Whether the form is a card of its own; not inside a page that already is one. */
  readonly framed = input(true);
  /** The new password is saved. */
  readonly changed = output<void>();

  protected readonly busy = signal(false);
  protected readonly done = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({
    currentPassword: '',
    newPassword: '',
    confirmPassword: '',
  });

  save(): void {
    if (this.busy()) {
      return;
    }
    const { currentPassword, newPassword, confirmPassword } = this.form.getRawValue();
    const local: FieldErrors = {};
    if (!currentPassword) {
      local['currentPassword'] = ['required'];
    }
    if (!newPassword) {
      local['newPassword'] = ['required'];
    } else if (newPassword !== confirmPassword) {
      local['confirmPassword'] = ['mismatch'];
    }
    this.done.set(false);
    this.general.set(null);
    this.errors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }

    this.busy.set(true);
    this.api.changePassword(currentPassword, newPassword).subscribe({
      next: () => {
        this.busy.set(false);
        this.done.set(true);
        this.form.reset();
        this.changed.emit();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.errors.set(failure.fields);
        this.general.set(failure.general);
      },
    });
  }
}
