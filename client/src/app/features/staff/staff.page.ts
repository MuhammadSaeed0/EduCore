import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, Injector, OnInit, afterNextRender, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { StaffUser } from '../../core/api/models';
import { UsersApi } from '../../core/api/users.api';
import { AuthService } from '../../core/auth.service';
import { ConfirmService } from '../../shared/confirm';
import { FieldErrors, failureText, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { countOf, roleName } from '../../shared/format';
import { frontDesk, permissionList } from '../../core/permissions';

/**
 * The centre's staff accounts: add a manager or an employee with a temporary password, edit the
 * details, change a role, deactivate or reactivate, give a new temporary password, and delete an
 * account that recorded nothing. Your own account is changed from the password page, not here.
 */
@Component({
  selector: 'app-staff-page',
  imports: [CardLabelsDirective, ReactiveFormsModule, FieldErrorsComponent],
  template: `
    <h1>الحسابات</h1>

    <section class="card" aria-labelledby="staff-title">
      <h2 id="staff-title">مستخدمو السنتر</h2>
      <table appCardLabels class="data staff">
        <thead>
          <tr>
            <th scope="col">الاسم</th>
            <th scope="col">الدخول</th>
            <th scope="col">الصلاحية</th>
            <th scope="col">الحالة</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (u of users(); track u.id) {
            <tr [attr.data-user]="u.id" [class.inactive]="!u.isActive">
              <td>
                {{ u.fullName }}
                @if (isMe(u)) {
                  <span class="badge">أنت</span>
                }
              </td>
              <td dir="ltr" class="login">
                @if (u.email; as email) {
                  <span class="email"
                    ><span>{{ beforeAt(email) }}</span
                    ><wbr /><span>{{ fromAt(email) }}</span></span
                  >
                } @else {
                  {{ u.phone }}
                }
              </td>
              <td class="role">
                {{ role(u.role) }}
                @if (u.role === 'Employee') {
                  <span class="cell-note">{{ permissionCount(u) }}</span>
                }
              </td>
              <td class="state">{{ u.isActive ? 'نشط' : 'موقوف' }}</td>
              <td class="row-actions">
                @if (!isMe(u)) {
                  <button type="button" class="edit" (click)="startEdit(u)" [disabled]="busy()">
                    تعديل
                  </button>
                  @if (u.role === 'Employee') {
                    <button
                      type="button"
                      class="permissions"
                      (click)="startPermissions(u)"
                      [disabled]="busy()"
                    >
                      الصلاحيات
                    </button>
                  }
                  <button type="button" class="role" (click)="toggleRole(u)" [disabled]="busy()">
                    {{ u.role === 'Manager' ? 'اجعله موظفًا' : 'اجعله مديرًا' }}
                  </button>
                  <button
                    type="button"
                    class="active"
                    (click)="toggleActive(u)"
                    [disabled]="busy()"
                  >
                    {{ u.isActive ? 'إيقاف' : 'تفعيل' }}
                  </button>
                  <button
                    type="button"
                    class="password"
                    (click)="startPassword(u)"
                    [disabled]="busy()"
                  >
                    كلمة مرور جديدة
                  </button>
                  <button type="button" class="danger" (click)="remove(u)" [disabled]="busy()">
                    حذف
                  </button>
                }
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="5">{{ loaded() ? 'لا توجد حسابات.' : 'جاري التحميل…' }}</td>
            </tr>
          }
        </tbody>
      </table>

      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (done(); as message) {
        <p class="status success" role="status">{{ message }}</p>
      }

      @if (editing(); as u) {
        <form class="edit" [formGroup]="details" (ngSubmit)="saveDetails(u)" novalidate>
          <h3>تعديل بيانات {{ u.fullName }}</h3>
          <div class="form-grid">
            <div class="field">
              <label for="edit-name">الاسم</label>
              <input id="edit-name" formControlName="fullName" maxlength="150" />
              <app-field-errors [errors]="editErrors()" field="fullName" />
            </div>
            <div class="field">
              <label for="edit-email">البريد الإلكتروني</label>
              <input id="edit-email" formControlName="email" dir="ltr" autocomplete="off" />
              <app-field-errors [errors]="editErrors()" field="email" />
            </div>
            <div class="field">
              <label for="edit-phone">الموبايل</label>
              <input id="edit-phone" formControlName="phone" dir="ltr" inputmode="tel" />
              <app-field-errors [errors]="editErrors()" field="phone" />
            </div>
          </div>
          <p class="muted">الدخول بالبريد أو بالموبايل، وكلمة المرور تبقى كما هي.</p>
          <div class="actions">
            <button type="submit" [disabled]="busy()">حفظ التعديل</button>
            <button type="button" class="secondary" (click)="editing.set(null)">إلغاء</button>
          </div>
        </form>
      }

      @if (granting(); as u) {
        <form
          class="permissions"
          (submit)="$event.preventDefault(); savePermissions(u)"
          novalidate
          aria-labelledby="permissions-title"
        >
          <h3 id="permissions-title">صلاحيات {{ u.fullName }}</h3>
          <p class="muted">
            الموظف يشوف القوائم دائمًا. اختر ما يقدر يعمله زيادة، والمدير له كل الصلاحيات. التغيير
            يسري من أول طلب بعد الحفظ، من غير ما يخرج ويدخل.
          </p>
          <fieldset class="permission-list">
            <legend class="visually-hidden">الصلاحيات</legend>
            @for (p of permissionList; track p.key) {
              <label class="permission" [class.chosen]="chosen().has(p.key)">
                <input
                  type="checkbox"
                  [id]="'permission-' + p.key"
                  [attr.data-permission]="p.key"
                  [checked]="chosen().has(p.key)"
                  (change)="choose(p.key, $any($event.target).checked)"
                />
                <span>
                  <span class="permission-name">{{ p.name }}</span>
                  <small class="muted">{{ p.hint }}</small>
                </span>
              </label>
            }
          </fieldset>
          <div class="actions">
            <button type="submit" [disabled]="busy()">حفظ الصلاحيات</button>
            <button type="button" class="secondary" (click)="chooseFrontDesk()">
              صلاحيات الاستقبال فقط
            </button>
            <button type="button" class="secondary" (click)="granting.set(null)">إلغاء</button>
          </div>
        </form>
      }

      @if (resetting(); as u) {
        <form class="reset" (submit)="$event.preventDefault(); savePassword(u)" novalidate>
          <h3>كلمة مرور مؤقتة جديدة لـ {{ u.fullName }}</h3>
          <div class="field">
            <label for="reset-password">كلمة المرور المؤقتة</label>
            <input
              id="reset-password"
              type="password"
              dir="ltr"
              autocomplete="new-password"
              [value]="newPassword()"
              (input)="newPassword.set($any($event.target).value)"
            />
            <app-field-errors [errors]="resetErrors()" field="password" />
          </div>
          <p class="muted">
            جلسات هذا الحساب المفتوحة تنتهي خلال دقيقتين، ويدخل بعدها بكلمة المرور الجديدة.
          </p>
          <div class="actions">
            <button type="submit" [disabled]="busy()">حفظ كلمة المرور</button>
            <button type="button" class="secondary" (click)="resetting.set(null)">إلغاء</button>
          </div>
        </form>
      }
    </section>

    <section class="card" aria-labelledby="add-title">
      <h2 id="add-title">إضافة حساب</h2>
      <form [formGroup]="form" (ngSubmit)="add()" novalidate>
        <div class="form-grid">
          <div class="field">
            <label for="staff-name">الاسم</label>
            <input id="staff-name" formControlName="fullName" maxlength="150" />
            <app-field-errors [errors]="addErrors()" field="fullName" />
          </div>
          <div class="field">
            <label for="staff-email">البريد الإلكتروني</label>
            <input id="staff-email" formControlName="email" dir="ltr" autocomplete="off" />
            <app-field-errors [errors]="addErrors()" field="email" />
          </div>
          <div class="field">
            <label for="staff-phone">الموبايل</label>
            <input id="staff-phone" formControlName="phone" dir="ltr" inputmode="tel" />
            <app-field-errors [errors]="addErrors()" field="phone" />
          </div>
          <div class="field">
            <label for="staff-role">الصلاحية</label>
            <select id="staff-role" formControlName="role">
              <option value="Employee">موظف</option>
              <option value="Manager">مدير</option>
            </select>
            <app-field-errors [errors]="addErrors()" field="role" />
          </div>
          <div class="field">
            <label for="staff-password">كلمة مرور مؤقتة</label>
            <input
              id="staff-password"
              type="password"
              formControlName="password"
              dir="ltr"
              autocomplete="new-password"
            />
            <app-field-errors [errors]="addErrors()" field="password" />
          </div>
        </div>
        <p class="muted">
          الدخول بالبريد أو بالموبايل. أرسل كلمة المرور المؤقتة لصاحب الحساب بطريقة آمنة، واطلب منه
          تغييرها بعد أول دخول.
        </p>
        <div class="actions">
          <button type="submit" [disabled]="busy()">إضافة الحساب</button>
        </div>
      </form>
    </section>
  `,
})
export class StaffPage implements OnInit {
  private readonly api = inject(UsersApi);
  private readonly auth = inject(AuthService);
  private readonly confirm = inject(ConfirmService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly injector = inject(Injector);

  protected readonly users = signal<StaffUser[]>([]);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly done = signal<string | null>(null);
  protected readonly addErrors = signal<FieldErrors>({});
  protected readonly editing = signal<StaffUser | null>(null);
  protected readonly editErrors = signal<FieldErrors>({});
  protected readonly resetting = signal<StaffUser | null>(null);
  protected readonly granting = signal<StaffUser | null>(null);
  protected readonly chosen = signal<ReadonlySet<string>>(new Set());
  protected readonly permissionList = permissionList;
  protected readonly newPassword = signal('');
  protected readonly resetErrors = signal<FieldErrors>({});

  protected readonly form = this.fb.group({
    fullName: '',
    email: '',
    phone: '',
    role: 'Employee',
    password: '',
  });

  protected readonly details = this.fb.group({ fullName: '', email: '', phone: '' });

  ngOnInit(): void {
    this.load();
  }

  protected isMe(user: StaffUser): boolean {
    return user.id === this.auth.user()?.id;
  }

  /** An e-mail in two parts, so a narrow column breaks it before the "@" and nowhere else. */
  protected beforeAt(email: string): string {
    const at = email.lastIndexOf('@');
    return at > 0 ? email.slice(0, at) : email;
  }

  protected fromAt(email: string): string {
    const at = email.lastIndexOf('@');
    return at > 0 ? email.slice(at) : '';
  }

  protected role(role: string): string {
    return roleName(role);
  }

  protected add(): void {
    const value = this.form.getRawValue();
    const local = this.missingDetails(value);
    if (!value.password) {
      local['password'] = ['required'];
    }
    this.addErrors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }

    this.run(
      this.api.add({
        fullName: value.fullName.trim(),
        email: value.email.trim() || null,
        phone: value.phone.trim() || null,
        role: value.role,
        password: value.password,
      }),
      `تمت إضافة ${value.fullName.trim()}.`,
      this.addErrors,
      () => this.form.reset(),
    );
  }

  protected startEdit(user: StaffUser): void {
    this.openForm();
    this.editErrors.set({});
    this.details.setValue({
      fullName: user.fullName,
      email: user.email ?? '',
      phone: user.phone ?? '',
    });
    this.editing.set(user);
    this.focus('edit-name');
  }

  protected saveDetails(user: StaffUser): void {
    const value = this.details.getRawValue();
    const local = this.missingDetails(value);
    this.editErrors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }
    this.run(
      this.api.update(user.id, {
        fullName: value.fullName.trim(),
        email: value.email.trim() || null,
        phone: value.phone.trim() || null,
      }),
      `تم حفظ بيانات ${value.fullName.trim()}.`,
      this.editErrors,
      () => this.editing.set(null),
    );
  }

  protected async remove(user: StaffUser): Promise<void> {
    const ok = await this.confirm.ask(
      `حذف حساب ${user.fullName} نهائيًا؟ لا يمكن التراجع عن الحذف.`,
      'حذف',
    );
    if (ok) {
      this.run(this.api.delete(user.id), `تم حذف حساب ${user.fullName}.`, undefined, () =>
        this.closeForms(),
      );
    }
  }

  protected toggleRole(user: StaffUser): void {
    const role = user.role === 'Manager' ? 'Employee' : 'Manager';
    this.run(this.api.setRole(user.id, role), `أصبح ${user.fullName} ${roleName(role)}.`);
  }

  protected async toggleActive(user: StaffUser): Promise<void> {
    if (
      user.isActive &&
      !(await this.confirm.ask(
        `إيقاف حساب ${user.fullName}؟ لن يستطيع الدخول، وتنتهي جلساته المفتوحة خلال دقيقتين.`,
        'إيقاف',
      ))
    ) {
      return;
    }
    this.run(
      this.api.setActive(user.id, !user.isActive),
      user.isActive ? `تم إيقاف حساب ${user.fullName}.` : `تم تفعيل حساب ${user.fullName}.`,
    );
  }

  protected permissionCount(user: StaffUser): string {
    return user.permissions.length === 0
      ? 'بدون صلاحيات إضافية'
      : countOf(user.permissions.length, 'permissions');
  }

  protected startPermissions(user: StaffUser): void {
    this.openForm();
    this.chosen.set(new Set(user.permissions));
    this.granting.set(user);
    this.focus('permission-' + permissionList[0].key);
  }

  protected choose(key: string, on: boolean): void {
    const next = new Set(this.chosen());
    if (on) {
      next.add(key);
    } else {
      next.delete(key);
    }
    this.chosen.set(next);
  }

  protected chooseFrontDesk(): void {
    this.chosen.set(new Set(frontDesk));
  }

  protected savePermissions(user: StaffUser): void {
    // Sent in the list's order, so the audit entry and the next load read the same way.
    const keys = permissionList.map((p) => p.key).filter((k) => this.chosen().has(k));
    this.run(
      this.api.setPermissions(user.id, keys),
      `تم حفظ صلاحيات ${user.fullName}.`,
      undefined,
      () => this.granting.set(null),
    );
  }

  protected startPassword(user: StaffUser): void {
    this.openForm();
    this.newPassword.set('');
    this.resetErrors.set({});
    this.resetting.set(user);
    this.focus('reset-password');
  }

  protected savePassword(user: StaffUser): void {
    if (!this.newPassword()) {
      this.resetErrors.set({ password: ['required'] });
      return;
    }
    this.run(
      this.api.setPassword(user.id, this.newPassword()),
      `تم حفظ كلمة المرور المؤقتة لـ ${user.fullName}.`,
      this.resetErrors,
      () => this.resetting.set(null),
    );
  }

  /** Name, and an e-mail or a phone to sign in with. */
  private missingDetails(value: { fullName: string; email: string; phone: string }): FieldErrors {
    const missing: FieldErrors = {};
    if (!value.fullName.trim()) {
      missing['fullName'] = ['required'];
    }
    if (!value.email.trim() && !value.phone.trim()) {
      missing['email'] = ['required'];
    }
    return missing;
  }

  private closeForms(): void {
    this.editing.set(null);
    this.resetting.set(null);
    this.granting.set(null);
  }

  /** One form at a time, without the previous change's message above it. */
  private openForm(): void {
    this.closeForms();
    this.error.set(null);
    this.done.set(null);
  }

  /** The forms open below the list, which may be off a phone's screen: go to the first field. */
  private focus(id: string): void {
    afterNextRender(() => document.getElementById(id)?.focus(), { injector: this.injector });
  }

  /** Runs a change, then reloads the list; field errors go to the given form, others to the page. */
  private run(
    request: Observable<StaffUser>,
    message: string,
    fieldErrors?: { set(value: FieldErrors): void },
    after?: () => void,
  ): void {
    this.busy.set(true);
    this.error.set(null);
    this.done.set(null);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.done.set(message);
        after?.();
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        if (fieldErrors && Object.keys(failure.fields).length > 0) {
          fieldErrors.set(failure.fields);
        } else {
          this.error.set(failureText(error));
        }
      },
    });
  }

  private load(): void {
    this.api.list().subscribe({
      next: (users) => {
        this.users.set(users);
        this.loaded.set(true);
      },
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }
}
