import { Component, OnInit, WritableSignal, computed, inject, signal } from '@angular/core';
import { FormControl, NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { PlatformAccountsApi } from '../../core/api/platform-accounts.api';
import { AssignablePlatformLevel, PlatformAccount } from '../../core/api/models';
import { CardLabelsDirective } from '../../shared/card-labels';
import { ConfirmService } from '../../shared/confirm';
import {
  FieldErrors,
  failureText,
  platformAccountMessages,
  readApiFailure,
} from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { platformLevelName } from '../../shared/format';
import { TemporaryPasswordComponent } from '../../shared/temporary-password';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';

interface LevelOption {
  value: AssignablePlatformLevel;
  label: string;
  hint: string;
}

/** What each level may do, in the order the forms offer them. */
const levelOptions: LevelOption[] = [
  {
    value: 'viewer',
    label: 'مشاهدة فقط',
    hint: 'يرى كل السناتر واشتراكاتها، ولا يستطيع تغيير أي شيء.',
  },
  {
    value: 'centres',
    label: 'إدارة السناتر',
    hint: 'يدير السناتر واشتراكاتها، دون إعدادات المنصة وحساباتها.',
  },
  {
    value: 'full',
    label: 'صلاحية كاملة',
    hint: 'كل شيء: السناتر والاشتراكات وإعدادات المنصة وحساباتها.',
  },
];

/**
 * The platform's own accounts: each signs in to the platform site with its e-mail, at the level it
 * was given. Accounts with full access add and change them; only the platform's owner gives full
 * access and changes the other full accounts; nobody changes the owner or their own account here.
 * The buttons follow those rules for the eye only: the API checks every change.
 */
@Component({
  selector: 'app-platform-accounts-page',
  imports: [
    CardLabelsDirective,
    ReactiveFormsModule,
    FieldErrorsComponent,
    TemporaryPasswordComponent,
  ],
  template: `
    <div class="page-header">
      <h1>حسابات المنصة</h1>
    </div>
    <p class="muted page-intro">
      كل حساب هنا يدخل موقع إدارة المنصة ببريده الإلكتروني، ويرى ويغيّر ما تسمح به صلاحيته.
    </p>

    @if (loadError(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <section class="card" aria-labelledby="accounts-title">
      <h2 id="accounts-title">الحسابات</h2>
      <table appCardLabels class="data accounts-list">
        <thead>
          <tr>
            <th scope="col">الاسم</th>
            <th scope="col">البريد الإلكتروني</th>
            <th scope="col">الصلاحية</th>
            <th scope="col">الحالة</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (a of accounts(); track a.id) {
            <tr [attr.data-account]="a.id" [class.inactive]="!a.isActive">
              <td>
                {{ a.fullName }}
                @if (a.id === myId()) {
                  <span class="badge">أنت</span>
                }
              </td>
              <td>
                <bdi dir="ltr">{{ a.email }}</bdi>
              </td>
              <td>
                <span class="badge level" [attr.data-level]="a.level">{{
                  levelName(a.level)
                }}</span>
              </td>
              <td>{{ a.isActive ? 'نشط' : 'موقوف' }}</td>
              <td class="row-actions">
                @if (canChange(a)) {
                  <button
                    type="button"
                    class="secondary edit"
                    [disabled]="busy()"
                    (click)="edit(a)"
                  >
                    تعديل
                  </button>
                  <button
                    type="button"
                    class="secondary toggle"
                    [disabled]="busy()"
                    (click)="toggle(a)"
                  >
                    {{ a.isActive ? 'إيقاف' : 'تفعيل' }}
                  </button>
                  <button
                    type="button"
                    class="secondary reset"
                    [disabled]="busy()"
                    (click)="resetPassword(a)"
                  >
                    إعادة تعيين كلمة المرور
                  </button>
                  <button
                    type="button"
                    class="danger delete"
                    [disabled]="busy()"
                    (click)="remove(a)"
                  >
                    حذف
                  </button>
                } @else {
                  <small class="muted why-not">{{ whyNot(a) }}</small>
                }
              </td>
            </tr>
          } @empty {
            @if (!loading()) {
              <tr>
                <td colspan="5">لا توجد حسابات بعد.</td>
              </tr>
            }
          }
        </tbody>
      </table>

      @if (listError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (done(); as message) {
        <p class="status success" role="status">{{ message }}</p>
      }

      @if (temporary(); as t) {
        <app-temporary-password
          [name]="t.name"
          [password]="t.password"
          (closed)="temporary.set(null)"
        />
      }

      @if (editing(); as a) {
        <form class="edit-account" [formGroup]="editForm" (ngSubmit)="save(a)" novalidate>
          <h3>تعديل حساب {{ a.fullName }}</h3>
          <div class="form-grid">
            <div class="field">
              <label for="edit-account-name">الاسم</label>
              <input id="edit-account-name" formControlName="fullName" maxlength="150" />
              <app-field-errors [errors]="editErrors()" field="fullName" />
            </div>
            <div class="field">
              <label for="edit-account-email">البريد الإلكتروني</label>
              <input
                id="edit-account-email"
                type="email"
                formControlName="email"
                dir="ltr"
                autocomplete="off"
              />
              <app-field-errors [errors]="editErrors()" field="email" />
            </div>
          </div>
          <fieldset class="levels">
            <legend>الصلاحية</legend>
            <div class="options">
              @for (option of levels; track option.value) {
                <label class="option">
                  <input
                    type="radio"
                    name="edit-level"
                    [value]="option.value"
                    [checked]="editForm.controls.level.value === option.value"
                    [disabled]="!offerable(option.value)"
                    (change)="pick(editForm.controls.level, option.value)"
                  />
                  <span
                    ><strong>{{ option.label }}</strong
                    ><small>{{ offerable(option.value) ? option.hint : ownerOnly }}</small></span
                  >
                </label>
              }
            </div>
            <app-field-errors
              [errors]="editErrors()"
              field="level"
              [overrides]="platformMessages"
            />
          </fieldset>
          <p class="muted">
            كلمة المرور تبقى كما هي. تغيير الصلاحية ينهي جلسات الحساب المفتوحة خلال دقيقتين، فيدخل
            من جديد بما أصبح له.
          </p>
          <div class="actions">
            <button type="submit" [disabled]="busy()">حفظ التعديل</button>
            <button type="button" class="secondary" (click)="stopEditing()">رجوع</button>
          </div>
        </form>
      }
    </section>

    <section class="card" aria-labelledby="add-account-title">
      <h2 id="add-account-title">إضافة حساب</h2>
      <form class="add-account" [formGroup]="addForm" (ngSubmit)="add()" novalidate>
        <div class="form-grid">
          <div class="field">
            <label for="account-name">الاسم</label>
            <input id="account-name" formControlName="fullName" maxlength="150" />
            <app-field-errors [errors]="addErrors()" field="fullName" />
          </div>
          <div class="field">
            <label for="account-email">البريد الإلكتروني</label>
            <input
              id="account-email"
              type="email"
              formControlName="email"
              dir="ltr"
              autocomplete="off"
            />
            <app-field-errors [errors]="addErrors()" field="email" />
          </div>
          <div class="field">
            <label for="account-password">كلمة مرور مؤقتة</label>
            <input
              id="account-password"
              type="password"
              formControlName="password"
              dir="ltr"
              autocomplete="new-password"
            />
            <app-field-errors [errors]="addErrors()" field="password" />
          </div>
        </div>
        <fieldset class="levels">
          <legend>الصلاحية</legend>
          <div class="options">
            @for (option of levels; track option.value) {
              <label class="option">
                <input
                  type="radio"
                  name="add-level"
                  [value]="option.value"
                  [checked]="addForm.controls.level.value === option.value"
                  [disabled]="!offerable(option.value)"
                  (change)="pick(addForm.controls.level, option.value)"
                />
                <span
                  ><strong>{{ option.label }}</strong
                  ><small>{{ offerable(option.value) ? option.hint : ownerOnly }}</small></span
                >
              </label>
            }
          </div>
          <app-field-errors [errors]="addErrors()" field="level" [overrides]="platformMessages" />
        </fieldset>
        @if (addError(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        <p class="muted">
          أرسل كلمة المرور المؤقتة لصاحب الحساب بطريقة آمنة، وسيطلب منه الموقع اختيار كلمة مرور خاصة
          به عند أول دخول.
        </p>
        <div class="actions">
          <button type="submit" [disabled]="busy()">إضافة الحساب</button>
        </div>
      </form>
    </section>
  `,
  styles: `
    .page-intro {
      margin-block-end: 1rem;
    }

    .levels {
      margin: 1rem 0 0.75rem;
      padding: 0;
      border: 0;
    }

    .levels legend {
      margin-block-end: 0.5rem;
      font-weight: 500;
    }

    .badge.level {
      margin-inline-start: 0;
    }

    .badge.level[data-level='owner'],
    .badge.level[data-level='full'] {
      background: color-mix(in srgb, var(--primary) 12%, var(--surface));
      color: var(--text);
    }

    tr.inactive td {
      color: var(--text-muted);
    }

    .edit-account {
      margin-block-start: 1.25rem;
      padding-block-start: 1.25rem;
      border-block-start: 1px solid var(--border);
    }
  `,
})
export class PlatformAccountsPage implements OnInit, HasUnsavedChanges {
  private readonly api = inject(PlatformAccountsApi);
  private readonly auth = inject(AuthService);
  private readonly confirm = inject(ConfirmService);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly levels = levelOptions;
  protected readonly platformMessages = platformAccountMessages;
  protected readonly ownerOnly = 'يمنحها مالك المنصة فقط.';

  protected readonly accounts = signal<PlatformAccount[]>([]);
  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly listError = signal<string | null>(null);
  protected readonly done = signal<string | null>(null);
  protected readonly addError = signal<string | null>(null);
  protected readonly addErrors = signal<FieldErrors>({});
  protected readonly editErrors = signal<FieldErrors>({});
  protected readonly editing = signal<PlatformAccount | null>(null);
  /** The temporary password just made, kept only while it is on the screen. */
  protected readonly temporary = signal<{ name: string; password: string } | null>(null);

  protected readonly myId = computed(() => this.auth.user()?.id ?? null);
  private readonly isOwner = this.auth.isPlatformOwner;

  protected readonly addForm = this.fb.group({
    fullName: '',
    email: '',
    password: '',
    level: 'viewer' as AssignablePlatformLevel,
  });

  protected readonly editForm = this.fb.group({
    fullName: '',
    email: '',
    level: 'viewer' as AssignablePlatformLevel,
  });

  ngOnInit(): void {
    this.reload();
  }

  hasUnsavedChanges(): boolean {
    return this.addForm.dirty || (this.editing() !== null && this.editForm.dirty);
  }

  protected levelName(level: string): string {
    return platformLevelName(level);
  }

  /** The radios are not bound to the form (a disabled choice stays disabled that way); they set it. */
  protected pick(
    control: FormControl<AssignablePlatformLevel>,
    level: AssignablePlatformLevel,
  ): void {
    control.setValue(level);
    control.markAsDirty();
  }

  /** Full access is the owner's to give; the other levels any full account gives. */
  protected offerable(level: AssignablePlatformLevel): boolean {
    return level !== 'full' || this.isOwner();
  }

  /** Whether the signed-in account may change this one (the API decides; this is for the buttons). */
  protected canChange(a: PlatformAccount): boolean {
    return a.id !== this.myId() && a.level !== 'owner' && (a.level !== 'full' || this.isOwner());
  }

  protected whyNot(a: PlatformAccount): string {
    if (a.id === this.myId()) {
      return 'غيّر كلمة مرورك من صفحة تغيير كلمة المرور.';
    }
    return a.level === 'owner' ? 'حساب مالك المنصة لا يتغير.' : 'يغيّره مالك المنصة فقط.';
  }

  async add(): Promise<void> {
    const value = this.addForm.getRawValue();
    const local: FieldErrors = {};
    if (!value.fullName.trim()) {
      local['fullName'] = ['required'];
    }
    if (!value.email.trim()) {
      local['email'] = ['required'];
    }
    if (!value.password) {
      local['password'] = ['required'];
    }
    this.temporary.set(null);
    this.done.set(null);
    this.addError.set(null);
    this.addErrors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }
    if (value.level === 'full' && !(await this.confirmFull(value.fullName.trim()))) {
      return;
    }

    this.busy.set(true);
    this.api
      .add({
        fullName: value.fullName.trim(),
        email: value.email.trim(),
        password: value.password,
        level: value.level,
      })
      .subscribe({
        next: (account) => {
          this.busy.set(false);
          this.addForm.reset();
          this.done.set(
            `تمت إضافة حساب ${account.fullName} (${platformLevelName(account.level)}).`,
          );
          this.reload();
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          if (Object.keys(failure.fields).some((field) => field !== 'id')) {
            this.addErrors.set(failure.fields);
          } else {
            this.addError.set(failureText(error, platformAccountMessages));
          }
        },
      });
  }

  edit(a: PlatformAccount): void {
    this.temporary.set(null);
    this.done.set(null);
    this.listError.set(null);
    this.editErrors.set({});
    this.editForm.reset({
      fullName: a.fullName,
      email: a.email ?? '',
      level: a.level === 'owner' ? 'full' : a.level,
    });
    this.editing.set(a);
  }

  stopEditing(): void {
    this.editing.set(null);
    this.editForm.reset();
  }

  async save(a: PlatformAccount): Promise<void> {
    const value = this.editForm.getRawValue();
    const local: FieldErrors = {};
    if (!value.fullName.trim()) {
      local['fullName'] = ['required'];
    }
    if (!value.email.trim()) {
      local['email'] = ['required'];
    }
    this.editErrors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }
    if (
      value.level === 'full' &&
      a.level !== 'full' &&
      !(await this.confirmFull(value.fullName.trim()))
    ) {
      return;
    }
    this.change(
      this.api.update(a.id, {
        fullName: value.fullName.trim(),
        email: value.email.trim(),
        level: value.level,
      }),
      `تم حفظ حساب ${value.fullName.trim()}.`,
      this.editErrors,
    );
  }

  async toggle(a: PlatformAccount): Promise<void> {
    if (
      a.isActive &&
      !(await this.confirm.ask(
        `إيقاف حساب ${a.fullName}؟ لن يستطيع الدخول، وتنتهي جلساته المفتوحة خلال دقيقتين.`,
        'إيقاف',
      ))
    ) {
      return;
    }
    this.change(
      this.api.setActive(a.id, !a.isActive),
      a.isActive ? `تم إيقاف حساب ${a.fullName}.` : `تم تفعيل حساب ${a.fullName}.`,
    );
  }

  async resetPassword(a: PlatformAccount): Promise<void> {
    const ok = await this.confirm.ask(
      `إعادة تعيين كلمة مرور ${a.fullName}؟ ستظهر لك كلمة مرور مؤقتة جديدة، ولن تعمل كلمته الحالية، وتنتهي جلساته المفتوحة خلال دقيقتين.`,
      'إعادة التعيين',
    );
    if (!ok) {
      return;
    }
    this.stopEditing();
    this.temporary.set(null);
    this.done.set(null);
    this.listError.set(null);
    this.busy.set(true);
    this.api.resetPassword(a.id).subscribe({
      next: ({ password }) => {
        this.busy.set(false);
        this.temporary.set({ name: a.fullName, password });
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.listError.set(failureText(error, platformAccountMessages));
      },
    });
  }

  async remove(a: PlatformAccount): Promise<void> {
    const ok = await this.confirm.ask(
      `حذف حساب ${a.fullName} نهائيًا؟ لا يمكن التراجع عن الحذف.`,
      'حذف',
    );
    if (ok) {
      this.change(this.api.delete(a.id), `تم حذف حساب ${a.fullName}.`);
    }
  }

  private confirmFull(name: string): Promise<boolean> {
    return this.confirm.ask(
      `منح ${name} صلاحية كاملة؟ سيستطيع تغيير إعدادات المنصة وإضافة حسابات وإيقافها.`,
      'منح صلاحية كاملة',
    );
  }

  /** Runs a change to one account, then reads the list again. */
  private change(
    request: Observable<PlatformAccount>,
    message: string,
    fieldErrors?: WritableSignal<FieldErrors>,
  ): void {
    this.busy.set(true);
    this.temporary.set(null);
    this.done.set(null);
    this.listError.set(null);
    fieldErrors?.set({});
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.stopEditing();
        this.done.set(message);
        this.reload();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        // An error about the account itself ("id") has no field to sit under.
        if (fieldErrors && Object.keys(failure.fields).some((field) => field !== 'id')) {
          fieldErrors.set(failure.fields);
        } else {
          this.listError.set(failureText(error, platformAccountMessages));
        }
      },
    });
  }

  private reload(): void {
    this.api.list().subscribe({
      next: (accounts) => {
        this.loading.set(false);
        this.loadError.set(null);
        this.accounts.set(accounts);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.loadError.set(readApiFailure(error).general);
      },
    });
  }
}
