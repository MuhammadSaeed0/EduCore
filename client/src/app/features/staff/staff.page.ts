import { CardLabelsDirective } from '../../shared/card-labels';
import {
  Component,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { StaffTitle, StaffUser } from '../../core/api/models';
import { StaffTitlesApi, UsersApi } from '../../core/api/users.api';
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
                {{ roleLabel(u) }}
                @if (u.role === 'Employee') {
                  <span class="cell-note">{{ permissionCount(u) }}</span>
                }
              </td>
              <td class="state">{{ u.isActive ? 'نشط' : 'موقوف' }}</td>
              <td class="row-actions">
                @if (canChange(u)) {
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
                  @if (u.role === 'Manager' || isMaster()) {
                    <button type="button" class="role" (click)="toggleRole(u)" [disabled]="busy()">
                      {{ u.role === 'Manager' ? 'اجعله موظفًا' : 'اجعله مديرًا' }}
                    </button>
                  }
                  @if (u.role === 'Manager' && isOwner()) {
                    <button
                      type="button"
                      class="master"
                      (click)="toggleMaster(u)"
                      [disabled]="busy()"
                    >
                      {{ u.level === 'master' ? 'إلغاء الماستر' : 'اجعله مديرًا ماستر' }}
                    </button>
                  }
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
            الموظف يشوف القوائم دائمًا. اختر وظيفة تحدد ما يقدر يعمله، أو صلاحيات خاصة به. التغيير
            يسري من أول طلب بعد الحفظ، من غير ما يخرج ويدخل.
          </p>
          @if (titles().length > 0) {
            <div class="field">
              <label for="grant-title">الوظيفة</label>
              <select id="grant-title" (change)="pickTitle($any($event.target).value)">
                <option value="" [selected]="grantTitle() === ''">صلاحيات خاصة</option>
                @for (t of titles(); track t.id) {
                  <option [value]="'' + t.id" [selected]="grantTitle() === '' + t.id">
                    {{ t.name }}
                  </option>
                }
              </select>
            </div>
          }
          <fieldset class="permission-list" [disabled]="grantTitle() !== ''">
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
            @if (grantTitle() === '') {
              <button type="button" class="secondary front-desk" (click)="chooseFrontDesk()">
                صلاحيات الاستقبال فقط
              </button>
            }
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
              @if (isMaster()) {
                <option value="Manager">مدير</option>
              }
            </select>
            <app-field-errors [errors]="addErrors()" field="role" />
          </div>
          @if (addingEmployee() && titles().length > 0) {
            <div class="field">
              <label for="staff-job">الوظيفة</label>
              <select id="staff-job" formControlName="titleId">
                <option value="">صلاحيات الاستقبال</option>
                @for (t of titles(); track t.id) {
                  <option [value]="'' + t.id">{{ t.name }}</option>
                }
              </select>
              <app-field-errors [errors]="addErrors()" field="titleId" />
            </div>
          }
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

    <section class="card titles" aria-labelledby="titles-title">
      <h2 id="titles-title">الوظائف</h2>
      <p class="muted">
        سمِّ وظائف الموظفين، مثل محاسب أو استقبال، وحدد صلاحيات كل وظيفة. تغيير صلاحيات وظيفة يسري على
        كل من يشغلها.
      </p>
      @if (titles().length > 0) {
        <table appCardLabels class="data staff-titles">
          <thead>
            <tr>
              <th scope="col">الوظيفة</th>
              <th scope="col">الصلاحيات</th>
              <th scope="col">الموظفون</th>
              <th scope="col"><span class="visually-hidden">إجراءات</span></th>
            </tr>
          </thead>
          <tbody>
            @for (t of titles(); track t.id) {
              <tr [attr.data-title]="t.id">
                <td>{{ t.name }}</td>
                <td>{{ titlePermissions(t) }}</td>
                <td>{{ t.members }}</td>
                <td class="row-actions">
                  <button type="button" class="edit" (click)="startTitle(t)" [disabled]="busy()">
                    تعديل
                  </button>
                  <button type="button" class="danger" (click)="removeTitle(t)" [disabled]="busy()">
                    حذف
                  </button>
                </td>
              </tr>
            }
          </tbody>
        </table>
      }

      @if (titleError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (titleDone(); as message) {
        <p class="status success" role="status">{{ message }}</p>
      }

      <form
        class="title"
        (submit)="$event.preventDefault(); saveTitle()"
        novalidate
        aria-labelledby="title-form-title"
      >
        <h3 id="title-form-title">
          {{ editingTitle() ? 'تعديل وظيفة ' + editingTitle()!.name : 'وظيفة جديدة' }}
        </h3>
        <div class="field">
          <label for="title-name">اسم الوظيفة</label>
          <input
            id="title-name"
            maxlength="60"
            [value]="titleName()"
            (input)="titleName.set($any($event.target).value)"
          />
          <app-field-errors [errors]="titleErrors()" field="name" />
        </div>
        <fieldset class="permission-list">
          <legend class="visually-hidden">صلاحيات الوظيفة</legend>
          @for (p of permissionList; track p.key) {
            <label class="permission" [class.chosen]="titleChosen().has(p.key)">
              <input
                type="checkbox"
                [id]="'title-permission-' + p.key"
                [attr.data-permission]="p.key"
                [checked]="titleChosen().has(p.key)"
                (change)="chooseForTitle(p.key, $any($event.target).checked)"
              />
              <span>
                <span class="permission-name">{{ p.name }}</span>
                <small class="muted">{{ p.hint }}</small>
              </span>
            </label>
          }
        </fieldset>
        <div class="actions">
          <button type="submit" [disabled]="busy()">
            {{ editingTitle() ? 'حفظ الوظيفة' : 'إضافة الوظيفة' }}
          </button>
          @if (editingTitle()) {
            <button type="button" class="secondary" (click)="resetTitleForm()">إلغاء</button>
          }
        </div>
      </form>
    </section>
  `,
})
export class StaffPage implements OnInit {
  private readonly api = inject(UsersApi);
  private readonly titlesApi = inject(StaffTitlesApi);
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
  /** The owner and master managers run the managers; only the owner makes masters. */
  protected readonly isOwner = this.auth.isOwner;
  protected readonly isMaster = this.auth.isMaster;

  protected readonly titles = signal<StaffTitle[]>([]);
  /** In the permissions form: the chosen title's id, or '' for permissions of the employee's own. */
  protected readonly grantTitle = signal('');
  protected readonly editingTitle = signal<StaffTitle | null>(null);
  protected readonly titleName = signal('');
  protected readonly titleChosen = signal<ReadonlySet<string>>(new Set());
  protected readonly titleErrors = signal<FieldErrors>({});
  protected readonly titleError = signal<string | null>(null);
  protected readonly titleDone = signal<string | null>(null);

  protected readonly form = this.fb.group({
    fullName: '',
    email: '',
    phone: '',
    role: 'Employee',
    password: '',
    titleId: '',
  });

  private readonly addRole = signal('Employee');
  protected readonly addingEmployee = computed(() => this.addRole() === 'Employee');

  protected readonly details = this.fb.group({ fullName: '', email: '', phone: '' });

  ngOnInit(): void {
    this.form.controls.role.valueChanges.subscribe((role) => this.addRole.set(role));
    this.load();
    this.loadTitles();
  }

  /**
   * What the signed-in manager may change on an account, the same rules the server keeps: never
   * your own or the owner's; a master manager only by the owner; a manager only by a master.
   */
  protected canChange(user: StaffUser): boolean {
    if (this.isMe(user) || user.level === 'owner') {
      return false;
    }
    if (user.level === 'master') {
      return this.isOwner();
    }
    return user.role !== 'Manager' || this.isMaster();
  }

  protected roleLabel(user: StaffUser): string {
    switch (user.level) {
      case 'owner':
        return 'المدير الماستر الأساسي';
      case 'master':
        return 'مدير ماستر';
    }
    return user.role === 'Employee' && user.titleName ? user.titleName : roleName(user.role);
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
        ...(value.role === 'Employee' && value.titleId ? { titleId: Number(value.titleId) } : {}),
      }),
      `تمت إضافة ${value.fullName.trim()}.`,
      this.addErrors,
      () => this.form.reset(),
      value.role === 'Employee' && value.titleId ? () => this.loadTitles() : undefined,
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
      this.run(
        this.api.delete(user.id),
        `تم حذف حساب ${user.fullName}.`,
        undefined,
        () => this.closeForms(),
        user.titleId ? () => this.loadTitles() : undefined,
      );
    }
  }

  protected toggleRole(user: StaffUser): void {
    const role = user.role === 'Manager' ? 'Employee' : 'Manager';
    this.run(
      this.api.setRole(user.id, role),
      `أصبح ${user.fullName} ${roleName(role)}.`,
      undefined,
      undefined,
      user.titleId ? () => this.loadTitles() : undefined,
    );
  }

  protected toggleMaster(user: StaffUser): void {
    const master = user.level !== 'master';
    this.run(
      this.api.setMaster(user.id, master),
      master ? `أصبح ${user.fullName} مديرًا ماستر.` : `أصبح ${user.fullName} مديرًا عاديًا.`,
    );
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
    this.grantTitle.set(user.titleId ? String(user.titleId) : '');
    this.granting.set(user);
    this.focus(this.titles().length > 0 ? 'grant-title' : 'permission-' + permissionList[0].key);
  }

  /** Picking a title shows its permissions; "permissions of their own" starts from those. */
  protected pickTitle(id: string): void {
    this.grantTitle.set(id);
    const title = this.titles().find((t) => String(t.id) === id);
    if (title) {
      this.chosen.set(new Set(title.permissions));
    }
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
    if (this.grantTitle() !== '') {
      this.run(
        this.api.setTitle(user.id, Number(this.grantTitle())),
        `تم حفظ وظيفة ${user.fullName}.`,
        undefined,
        () => this.granting.set(null),
        () => this.loadTitles(),
      );
      return;
    }
    // Sent in the list's order, so the audit entry and the next load read the same way.
    const keys = permissionList.map((p) => p.key).filter((k) => this.chosen().has(k));
    this.run(
      this.api.setPermissions(user.id, keys),
      `تم حفظ صلاحيات ${user.fullName}.`,
      undefined,
      () => this.granting.set(null),
      // Leaving a title changes its count of members.
      user.titleId ? () => this.loadTitles() : undefined,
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

  protected titlePermissions(title: StaffTitle): string {
    return title.permissions.length === 0
      ? 'بدون صلاحيات إضافية'
      : countOf(title.permissions.length, 'permissions');
  }

  protected startTitle(title: StaffTitle): void {
    this.titleErrors.set({});
    this.titleError.set(null);
    this.titleDone.set(null);
    this.editingTitle.set(title);
    this.titleName.set(title.name);
    this.titleChosen.set(new Set(title.permissions));
    this.focus('title-name');
  }

  protected resetTitleForm(): void {
    this.editingTitle.set(null);
    this.titleName.set('');
    this.titleChosen.set(new Set());
    this.titleErrors.set({});
  }

  protected chooseForTitle(key: string, on: boolean): void {
    const next = new Set(this.titleChosen());
    if (on) {
      next.add(key);
    } else {
      next.delete(key);
    }
    this.titleChosen.set(next);
  }

  protected saveTitle(): void {
    const name = this.titleName().trim();
    if (!name) {
      this.titleErrors.set({ name: ['required'] });
      return;
    }
    const input = {
      name,
      permissions: permissionList.map((p) => p.key).filter((k) => this.titleChosen().has(k)),
    };
    const editing = this.editingTitle();
    this.runTitle(
      editing ? this.titlesApi.update(editing.id, input) : this.titlesApi.add(input),
      editing ? `تم حفظ وظيفة ${name}.` : `تمت إضافة وظيفة ${name}.`,
      // Its members' permissions changed with it.
      () => this.load(),
    );
  }

  protected async removeTitle(title: StaffTitle): Promise<void> {
    const note = title.members > 0 ? ' من يشغلها يحتفظ بصلاحياته الحالية كصلاحيات خاصة به.' : '';
    if (await this.confirm.ask(`حذف وظيفة ${title.name}؟${note}`, 'حذف')) {
      this.runTitle(this.titlesApi.delete(title.id), `تم حذف وظيفة ${title.name}.`, () =>
        this.load(),
      );
    }
  }

  private runTitle(request: Observable<StaffTitle>, message: string, after: () => void): void {
    this.busy.set(true);
    this.titleError.set(null);
    this.titleDone.set(null);
    request.subscribe({
      next: () => {
        this.busy.set(false);
        this.titleDone.set(message);
        this.resetTitleForm();
        this.loadTitles();
        after();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        if (Object.keys(failure.fields).some((f) => f === 'name' || f === 'permissions')) {
          this.titleErrors.set(failure.fields);
        } else {
          this.titleError.set(failureText(error));
        }
      },
    });
  }

  private loadTitles(): void {
    this.titlesApi.list().subscribe({
      next: (titles) => this.titles.set(titles),
      error: (error: unknown) => this.titleError.set(failureText(error)),
    });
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
    reload?: () => void,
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
        reload?.();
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
