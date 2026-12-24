import {
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import { Observable } from 'rxjs';
import { Teacher } from '../../core/api/models';
import { TeacherAccount, TeachersApi } from '../../core/api/teachers.api';
import { ConfirmService } from '../../shared/confirm';
import { FieldErrors, errorMessage, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';

/** Fields the forms show their own errors under; anything else is said above the buttons. */
const formFields = ['email', 'phone', 'password'];

/**
 * A teacher's own sign-in account, for the manager: make one (same password rules as staff
 * accounts), turn it off or on, give a new password, allow phone numbers, or delete it.
 * With an account the teacher sees only their groups, attendance, marks and their own pay.
 */
@Component({
  selector: 'app-teacher-account',
  imports: [FieldErrorsComponent],
  template: `
    <section class="card teacher-account" aria-labelledby="account-title">
      <div class="page-header">
        <h2 id="account-title" tabindex="-1">حساب {{ teacher().fullName }}</h2>
        <button type="button" class="secondary" (click)="closed.emit()">إغلاق</button>
      </div>

      @if (problem(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (done(); as message) {
        <p class="status success" role="status">{{ message }}</p>
      }

      @if (account(); as a) {
        @if (!a.exists) {
          @if (!teacher().isActive) {
            <p class="status">المدرس مؤرشف. استرجعه أولًا لعمل حساب له.</p>
          } @else {
            <p class="muted">
              بالحساب يدخل المدرس على موقع السنتر ويشوف مجموعاته بس: الحضور والدرجات، ومستحقاته. لا
              يشوف أي فلوس غير مستحقاته، ولا أرقام الطلاب إلا لو سمحت.
            </p>
            <form (submit)="$event.preventDefault(); create()" novalidate>
              <div class="form-grid">
                <div class="field">
                  <label for="account-phone">الموبايل</label>
                  <input
                    id="account-phone"
                    dir="ltr"
                    inputmode="tel"
                    autocomplete="off"
                    [value]="phone()"
                    (input)="phone.set($any($event.target).value)"
                  />
                  <app-field-errors [errors]="errors()" field="phone" />
                </div>
                <div class="field">
                  <label for="account-email">البريد الإلكتروني</label>
                  <input
                    id="account-email"
                    dir="ltr"
                    autocomplete="off"
                    [value]="email()"
                    (input)="email.set($any($event.target).value)"
                  />
                  <app-field-errors [errors]="errors()" field="email" />
                </div>
                <div class="field">
                  <label for="account-password">كلمة مرور مؤقتة</label>
                  <input
                    id="account-password"
                    type="password"
                    dir="ltr"
                    autocomplete="new-password"
                    [value]="password()"
                    (input)="password.set($any($event.target).value)"
                  />
                  <app-field-errors [errors]="errors()" field="password" />
                </div>
              </div>
              <label class="toggle">
                <input
                  type="checkbox"
                  [checked]="phones()"
                  (change)="phones.set($any($event.target).checked)"
                />
                يشوف أرقام موبايل الطلاب
              </label>
              <p class="muted">
                الدخول بالموبايل أو بالبريد. أرسل كلمة المرور المؤقتة للمدرس بطريقة آمنة، واطلب منه
                تغييرها بعد أول دخول.
              </p>
              <div class="actions">
                <button type="submit" [disabled]="busy()">إنشاء الحساب</button>
              </div>
            </form>
          }
        } @else {
          <dl class="details">
            <dt>الدخول</dt>
            <dd dir="ltr">{{ a.phone ?? a.email }}</dd>
            <dt>الحالة</dt>
            <dd>{{ a.isActive ? 'نشط' : 'موقوف' }}</dd>
          </dl>
          <label class="toggle">
            <input
              type="checkbox"
              [checked]="a.showStudentPhones"
              [disabled]="busy()"
              (change)="setPhones($any($event.target).checked)"
            />
            يشوف أرقام موبايل الطلاب
          </label>

          @if (resetting()) {
            <form class="reset" (submit)="$event.preventDefault(); savePassword()" novalidate>
              <div class="field">
                <label for="account-new-password">كلمة المرور المؤقتة الجديدة</label>
                <input
                  id="account-new-password"
                  type="password"
                  dir="ltr"
                  autocomplete="new-password"
                  [value]="password()"
                  (input)="password.set($any($event.target).value)"
                />
                <app-field-errors [errors]="errors()" field="password" />
              </div>
              <div class="actions">
                <button type="submit" [disabled]="busy()">حفظ كلمة المرور</button>
                <button type="button" class="secondary" (click)="resetting.set(false)">
                  إلغاء
                </button>
              </div>
            </form>
          } @else {
            <div class="actions">
              <button type="button" class="secondary" [disabled]="busy()" (click)="startReset()">
                كلمة مرور جديدة
              </button>
              <button type="button" class="secondary" [disabled]="busy()" (click)="toggleActive(a)">
                {{ a.isActive ? 'إيقاف الحساب' : 'تفعيل الحساب' }}
              </button>
              <button type="button" class="danger" [disabled]="busy()" (click)="remove()">
                حذف الحساب
              </button>
            </div>
          }
        }
      }
    </section>
  `,
})
export class TeacherAccountComponent {
  private readonly api = inject(TeachersApi);
  private readonly confirm = inject(ConfirmService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  readonly teacher = input.required<Teacher>();
  readonly closed = output<void>();

  protected readonly account = signal<TeacherAccount | null>(null);
  protected readonly phone = signal('');
  protected readonly email = signal('');
  protected readonly password = signal('');
  protected readonly phones = signal(false);
  protected readonly resetting = signal(false);
  protected readonly busy = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly problem = signal<string | null>(null);
  protected readonly done = signal<string | null>(null);

  constructor() {
    // Reads the account again when the manager opens another teacher's.
    effect(() => {
      const id = this.teacher().id;
      untracked(() => this.load(id));
      // Brings the panel into view above the list, for keyboard users too.
      afterNextRender(() => this.host.nativeElement.querySelector('h2')?.focus(), {
        injector: this.injector,
      });
    });
  }

  private load(id: number): void {
    this.account.set(null);
    this.phone.set('');
    this.email.set('');
    this.password.set('');
    this.phones.set(false);
    this.resetting.set(false);
    this.errors.set({});
    this.problem.set(null);
    this.done.set(null);
    this.api.account(id).subscribe({
      next: (account) => this.account.set(account),
      error: (error: unknown) => this.problem.set(readApiFailure(error).general),
    });
  }

  protected create(): void {
    const local: FieldErrors = {};
    if (!this.phone().trim() && !this.email().trim()) {
      local['phone'] = ['required'];
    }
    if (!this.password()) {
      local['password'] = ['required'];
    }
    this.errors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }
    this.run(
      this.api.createAccount(this.teacher().id, {
        phone: this.phone().trim() || null,
        email: this.email().trim() || null,
        password: this.password(),
        showStudentPhones: this.phones(),
      }),
      'تم إنشاء الحساب. أرسل بيانات الدخول للمدرس.',
    );
  }

  protected startReset(): void {
    this.password.set('');
    this.errors.set({});
    this.done.set(null);
    this.resetting.set(true);
  }

  protected savePassword(): void {
    if (!this.password()) {
      this.errors.set({ password: ['required'] });
      return;
    }
    this.run(
      this.api.setAccountPassword(this.teacher().id, this.password()),
      'تم حفظ كلمة المرور الجديدة.',
    );
  }

  protected setPhones(show: boolean): void {
    this.run(
      this.api.setAccountPhones(this.teacher().id, show),
      show ? 'سيظهر للمدرس أرقام موبايل طلابه.' : 'لن تظهر للمدرس أرقام الطلاب.',
    );
  }

  protected async toggleActive(account: TeacherAccount): Promise<void> {
    if (
      account.isActive &&
      !(await this.confirm.ask(
        `إيقاف حساب ${this.teacher().fullName}؟ لن يستطيع الدخول حتى تفعله مرة أخرى.`,
        'إيقاف',
      ))
    ) {
      return;
    }
    this.run(
      this.api.setAccountActive(this.teacher().id, !account.isActive),
      account.isActive ? 'تم إيقاف الحساب.' : 'تم تفعيل الحساب.',
    );
  }

  protected async remove(): Promise<void> {
    if (!(await this.confirm.ask(`حذف حساب ${this.teacher().fullName}؟`, 'حذف'))) {
      return;
    }
    this.run(this.api.deleteAccount(this.teacher().id), 'تم حذف الحساب.');
  }

  private run(request: Observable<TeacherAccount>, message: string): void {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.problem.set(null);
    this.done.set(null);
    request.subscribe({
      next: (account) => {
        this.busy.set(false);
        this.account.set(account);
        this.resetting.set(false);
        this.password.set('');
        this.errors.set({});
        this.done.set(message);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        const shown = Object.fromEntries(
          Object.entries(failure.fields).filter(([field]) => formFields.includes(field)),
        );
        const other = Object.entries(failure.fields)
          .filter(([field]) => !formFields.includes(field))
          .flatMap(([, codes]) => codes.map(errorMessage));
        this.errors.set(shown);
        this.problem.set(failure.general ?? (other.length ? other.join(' ') : null));
      },
    });
  }
}
