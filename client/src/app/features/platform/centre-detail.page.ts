import { CardLabelsDirective } from '../../shared/card-labels';
import {
  Component,
  OnInit,
  WritableSignal,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, map } from 'rxjs';
import { PlatformApi } from '../../core/api/platform.api';
import { AuthService } from '../../core/auth.service';
import {
  PlatformCentre,
  PlatformDomain,
  PlatformManager,
  PlatformPlan,
} from '../../core/api/models';
import { ConfirmService } from '../../shared/confirm';
import { FieldErrors, failureText, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { centreStatusNames, planName } from '../../shared/format';
import { AuditTrailComponent } from '../../shared/audit-trail';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { FeaturesEditorComponent } from '../../shared/features-editor';
import { LimitsEditorComponent } from '../../shared/limits-editor';
import { TemporaryPasswordComponent } from '../../shared/temporary-password';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';
import { ScrollRowDirective } from '../../shared/scroll-row';
import { CentreBillingComponent } from './centre-billing';

/** The centre page's tabs, in order; the chosen one is kept in the address as `?tab=`. */
const centreTabs = [
  { id: 'details', label: 'البيانات' },
  { id: 'plan', label: 'الخطة' },
  { id: 'billing', label: 'الاشتراك' },
  { id: 'domains', label: 'النطاقات' },
  { id: 'managers', label: 'المديرون' },
  { id: 'features', label: 'المميزات' },
  { id: 'limits', label: 'الحدود' },
  { id: 'branding', label: 'الشكل' },
  { id: 'audit', label: 'سجل العمليات' },
] as const;

type CentreTab = (typeof centreTabs)[number]['id'];

/** A missing or unknown `?tab=` opens the details. */
function readTab(value: string | null): CentreTab {
  return centreTabs.find((t) => t.id === value)?.id ?? 'details';
}

/** One centre: its details, plan, status, domains and managers, one tab at a time. */
@Component({
  selector: 'app-platform-centre-detail-page',
  imports: [
    CardLabelsDirective,
    ReactiveFormsModule,
    RouterLink,
    FieldErrorsComponent,
    CentreBillingComponent,
    AuditTrailComponent,
    BrandingEditorComponent,
    FeaturesEditorComponent,
    LimitsEditorComponent,
    ScrollRowDirective,
    TemporaryPasswordComponent,
  ],
  template: `
    <p><a routerLink="/centres">كل السناتر</a></p>

    @if (loadError(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (centre(); as c) {
      <div class="page-header">
        <h1>
          {{ c.name }}
          <span class="badge" [attr.data-status]="c.status">{{ statusNames[c.status] }}</span>
        </h1>
        @if (!readOnly()) {
          <div class="actions">
            @if (c.status === 1) {
              <button type="button" class="danger" [disabled]="busy()" (click)="suspend(c)">
                إيقاف السنتر
              </button>
            } @else {
              <button type="button" [disabled]="busy()" (click)="activate(c)">تفعيل السنتر</button>
            }
          </div>
        }
      </div>
      @if (readOnly()) {
        <p class="status read-only-note" role="note">
          حسابك للمشاهدة فقط: ترى كل بيانات السنتر، ولا تستطيع تغيير شيء فيها.
        </p>
      }
      @if (actionError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      <div
        appScrollRow
        class="tabs scroll-row centre-tabs"
        role="tablist"
        aria-label="أقسام صفحة السنتر"
        (keydown)="moveFocus($event)"
      >
        @for (tab of tabs; track tab.id) {
          <button
            type="button"
            role="tab"
            [id]="'centre-tab-' + tab.id"
            [attr.aria-selected]="current() === tab.id"
            [attr.aria-controls]="'centre-panel-' + tab.id"
            [attr.tabindex]="current() === tab.id ? 0 : -1"
            (click)="open(tab.id)"
          >
            {{ tab.label }}
          </button>
        }
      </div>

      <div
        role="tabpanel"
        [id]="'centre-panel-' + current()"
        [attr.aria-labelledby]="'centre-tab-' + current()"
      >
        @switch (current()) {
          @case ('details') {
            <section class="card" aria-labelledby="details-title">
              <h2 id="details-title">البيانات</h2>
              <p>
                المعرّف: <span dir="ltr">{{ c.slug }}</span>
              </p>
              <form [formGroup]="details" (ngSubmit)="saveDetails(c)" novalidate>
                <div class="form-grid">
                  <div class="field wide">
                    <label for="centre-name">اسم السنتر</label>
                    <input id="centre-name" formControlName="name" maxlength="150" />
                    <app-field-errors [errors]="detailErrors()" field="name" />
                  </div>
                  <div class="field">
                    <label for="centre-phone">التليفون</label>
                    <input id="centre-phone" formControlName="phone" dir="ltr" inputmode="tel" />
                    <app-field-errors [errors]="detailErrors()" field="phone" />
                  </div>
                  <div class="field wide">
                    <label for="centre-address">العنوان</label>
                    <input id="centre-address" formControlName="address" maxlength="300" />
                    <app-field-errors [errors]="detailErrors()" field="address" />
                  </div>
                </div>
                @if (!readOnly()) {
                  <div class="actions">
                    <button type="submit" [disabled]="busy()">حفظ البيانات</button>
                  </div>
                }
              </form>
            </section>
          }
          @case ('plan') {
            <section class="card" aria-labelledby="plan-title">
              <h2 id="plan-title">الخطة</h2>
              <p>
                الخطة الحالية: <strong>{{ plan(c.planCode) }}</strong>
              </p>
              <div class="field">
                <label for="centre-plan">تغيير الخطة</label>
                <select
                  id="centre-plan"
                  [disabled]="readOnly()"
                  (change)="selectedPlan.set(+$any($event.target).value)"
                >
                  @for (p of plans(); track p.id) {
                    <option [value]="p.id" [selected]="p.id === selectedPlan()">
                      {{ plan(p.code) }}
                    </option>
                  }
                </select>
              </div>
              <p class="muted">
                اختيارات السنتر للمميزات تبقى محفوظة؛ المميزات خارج الخطة الجديدة تتوقف تلقائيًا،
                وعدد الطلاب والحسابات المسموح يتبع الخطة الجديدة بدون حذف شيء.
              </p>
              @if (c.isEarlyCentre) {
                <p class="status early-centre">
                  هذا السنتر من قبل التقسيمة الجديدة: مميزاته التي كانت في كل الخطط باقية معه، وحدود
                  الخطط لا تنطبق عليه.
                </p>
              }
              @if (!readOnly()) {
                <div class="actions">
                  <button
                    type="button"
                    [disabled]="busy() || selectedPlan() === c.planId"
                    (click)="changePlan(c, selectedPlan()!)"
                  >
                    حفظ الخطة
                  </button>
                </div>
              }
            </section>
          }
          @case ('domains') {
            <section class="card" aria-labelledby="domains-title">
              <h2 id="domains-title">النطاقات</h2>
              <table appCardLabels class="data">
                <thead>
                  <tr>
                    <th scope="col">النطاق</th>
                    <th scope="col"><span class="visually-hidden">إجراءات</span></th>
                  </tr>
                </thead>
                <tbody>
                  @for (d of c.domains; track d.id) {
                    <tr [attr.data-host]="d.hostName">
                      <td>
                        <span dir="ltr">{{ d.hostName }}</span>
                        @if (d.isPrimary) {
                          <span class="badge">أساسي</span>
                        }
                      </td>
                      <td class="row-actions">
                        @if (!d.isPrimary && !readOnly()) {
                          <button
                            type="button"
                            class="secondary"
                            [disabled]="busy()"
                            (click)="makePrimary(c, d)"
                          >
                            جعله أساسيًا
                          </button>
                          <button
                            type="button"
                            class="danger"
                            [disabled]="busy()"
                            (click)="removeDomain(c, d)"
                          >
                            حذف
                          </button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
              @if (!readOnly()) {
                <form class="inline-form" [formGroup]="domain" (ngSubmit)="addDomain(c)" novalidate>
                  <div class="field">
                    <label for="new-domain">نطاق جديد</label>
                    <input
                      id="new-domain"
                      formControlName="hostName"
                      maxlength="253"
                      dir="ltr"
                      autocomplete="off"
                      placeholder="www.alnoor.com"
                    />
                    <app-field-errors [errors]="domainErrors()" field="hostName" />
                  </div>
                  <button type="submit" [disabled]="busy()">إضافة</button>
                </form>
              }
            </section>
          }
          @case ('managers') {
            <section class="card" aria-labelledby="managers-title">
              <h2 id="managers-title">المديرون</h2>
              <table appCardLabels class="data">
                <thead>
                  <tr>
                    <th scope="col">الاسم</th>
                    <th scope="col">الدخول</th>
                    <th scope="col">الحالة</th>
                    <th scope="col"><span class="visually-hidden">إجراءات</span></th>
                  </tr>
                </thead>
                <tbody>
                  @for (m of c.managers; track m.id) {
                    <tr [attr.data-manager]="m.id">
                      <td>
                        {{ m.fullName }}
                        @if (m.isOwner) {
                          <span class="badge owner">المدير الماستر الأساسي</span>
                        }
                      </td>
                      <td dir="ltr">{{ m.email ?? m.phone }}</td>
                      <td>{{ m.isActive ? 'نشط' : 'موقوف' }}</td>
                      <td class="row-actions">
                        @if (!readOnly()) {
                          <button
                            type="button"
                            class="secondary"
                            [disabled]="busy()"
                            (click)="editManager(m)"
                          >
                            تعديل
                          </button>
                          <button
                            type="button"
                            class="secondary"
                            [disabled]="busy()"
                            (click)="toggleManager(c, m)"
                          >
                            {{ m.isActive ? 'إيقاف' : 'تفعيل' }}
                          </button>
                          <button
                            type="button"
                            class="secondary reset"
                            [disabled]="busy()"
                            (click)="resetManager(c, m)"
                          >
                            إعادة تعيين كلمة المرور
                          </button>
                          @if (!m.isOwner && m.isActive) {
                            <button
                              type="button"
                              class="secondary make-owner"
                              [disabled]="busy()"
                              (click)="makeOwner(c, m)"
                            >
                              اجعله المدير الماستر الأساسي
                            </button>
                          }
                          <button
                            type="button"
                            class="danger"
                            [disabled]="busy()"
                            (click)="deleteManager(c, m)"
                          >
                            حذف
                          </button>
                        }
                      </td>
                    </tr>
                  } @empty {
                    <tr>
                      <td colspan="4">لا يوجد مدير بعد.</td>
                    </tr>
                  }
                </tbody>
              </table>

              @if (managerError(); as message) {
                <p class="status error" role="alert">{{ message }}</p>
              }
              @if (managerDone(); as message) {
                <p class="status success" role="status">{{ message }}</p>
              }

              @if (temporary(); as t) {
                <app-temporary-password
                  [name]="t.name"
                  [password]="t.password"
                  (closed)="temporary.set(null)"
                />
              }

              @if (editing(); as m) {
                @if (!readOnly()) {
                  <form
                    class="edit-manager"
                    [formGroup]="managerEdit"
                    (ngSubmit)="saveManager(c, m)"
                    novalidate
                  >
                    <h3>تعديل بيانات {{ m.fullName }}</h3>
                    <div class="form-grid">
                      <div class="field">
                        <label for="edit-manager-name">الاسم</label>
                        <input id="edit-manager-name" formControlName="fullName" maxlength="150" />
                        <app-field-errors [errors]="editErrors()" field="fullName" />
                      </div>
                      <div class="field">
                        <label for="edit-manager-email">البريد الإلكتروني</label>
                        <input
                          id="edit-manager-email"
                          formControlName="email"
                          dir="ltr"
                          autocomplete="off"
                        />
                        <app-field-errors [errors]="editErrors()" field="email" />
                      </div>
                      <div class="field">
                        <label for="edit-manager-phone">الموبايل</label>
                        <input
                          id="edit-manager-phone"
                          formControlName="phone"
                          dir="ltr"
                          inputmode="tel"
                        />
                        <app-field-errors [errors]="editErrors()" field="phone" />
                      </div>
                    </div>
                    <p class="muted">الدخول بالبريد أو بالموبايل، وكلمة المرور تبقى كما هي.</p>
                    <div class="actions">
                      <button type="submit" [disabled]="busy()">حفظ التعديل</button>
                      <button type="button" class="secondary" (click)="editing.set(null)">
                        رجوع
                      </button>
                    </div>
                  </form>
                }
              }

              @if (!readOnly()) {
                <form [formGroup]="manager" (ngSubmit)="addManager(c)" novalidate>
                  <h3>إضافة مدير</h3>
                  <div class="form-grid">
                    <div class="field">
                      <label for="manager-name">الاسم</label>
                      <input id="manager-name" formControlName="fullName" maxlength="150" />
                      <app-field-errors [errors]="managerErrors()" field="fullName" />
                    </div>
                    <div class="field">
                      <label for="manager-email">البريد الإلكتروني</label>
                      <input
                        id="manager-email"
                        formControlName="email"
                        dir="ltr"
                        autocomplete="off"
                      />
                      <app-field-errors [errors]="managerErrors()" field="email" />
                    </div>
                    <div class="field">
                      <label for="manager-phone">الموبايل</label>
                      <input id="manager-phone" formControlName="phone" dir="ltr" inputmode="tel" />
                      <app-field-errors [errors]="managerErrors()" field="phone" />
                    </div>
                    <div class="field">
                      <label for="manager-password">كلمة مرور مؤقتة</label>
                      <input
                        id="manager-password"
                        type="password"
                        formControlName="password"
                        dir="ltr"
                        autocomplete="new-password"
                      />
                      <app-field-errors [errors]="managerErrors()" field="password" />
                    </div>
                  </div>
                  <p class="muted">
                    أرسل كلمة المرور المؤقتة للمدير بطريقة آمنة، وسيطلب منه الموقع اختيار كلمة مرور
                    خاصة به عند أول دخول.
                  </p>
                  <div class="actions">
                    <button type="submit" [disabled]="busy()">إضافة المدير</button>
                  </div>
                </form>
              }
            </section>
          }
          @case ('billing') {
            <app-centre-billing
              [centreId]="c.id"
              [readOnly]="readOnly()"
              [renew]="renew()"
              (renewOpened)="renewOpened()"
            />
          }
          @case ('features') {
            <app-features-editor
              [centreId]="c.id"
              [planCode]="c.planCode"
              [readOnly]="readOnly()"
            />
          }
          @case ('limits') {
            <app-limits-editor [centreId]="c.id" [readOnly]="readOnly()" />
          }
          @case ('branding') {
            <app-branding-editor [centreId]="c.id" [name]="c.name" [readOnly]="readOnly()" />
          }
          @case ('audit') {
            <section class="card" aria-labelledby="audit-title">
              <h2 id="audit-title">سجل العمليات</h2>
              <app-audit-trail [centreId]="c.id" />
            </section>
          }
        }
      </div>
    }
  `,
})
export class PlatformCentreDetailPage implements OnInit, HasUnsavedChanges {
  private readonly branding = viewChild(BrandingEditorComponent);
  private readonly limits = viewChild(LimitsEditorComponent);

  hasUnsavedChanges(): boolean {
    return (
      (this.branding()?.hasUnsavedChanges() ?? false) ||
      (this.limits()?.hasUnsavedChanges() ?? false)
    );
  }

  private readonly api = inject(PlatformApi);
  /**
   * A view-only account: the page shows everything and offers no change. For the eye only: the API
   * refuses its changes anyway (403 read_only).
   */
  protected readonly readOnly = inject(AuthService).isPlatformViewer;
  private readonly confirm = inject(ConfirmService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly id = Number(this.route.snapshot.paramMap.get('id'));

  protected readonly tabs = centreTabs;

  /** Read from the address, so reload, back/forward and shared links keep the tab. */
  protected readonly current = toSignal(
    this.route.queryParamMap.pipe(map((params) => readTab(params.get('tab')))),
    { initialValue: readTab(this.route.snapshot.queryParamMap.get('tab')) },
  );

  /** `?renew=1`, from the billing list: open the renewal with the subscription tab. */
  protected readonly renew = toSignal(
    this.route.queryParamMap.pipe(map((params) => params.get('renew') === '1')),
    { initialValue: this.route.snapshot.queryParamMap.get('renew') === '1' },
  );

  protected readonly centre = signal<PlatformCentre | null>(null);
  protected readonly plans = signal<PlatformPlan[]>([]);
  protected readonly busy = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly actionError = signal<string | null>(null);
  protected readonly detailErrors = signal<FieldErrors>({});
  protected readonly domainErrors = signal<FieldErrors>({});
  protected readonly managerErrors = signal<FieldErrors>({});
  protected readonly managerError = signal<string | null>(null);
  protected readonly managerDone = signal<string | null>(null);
  protected readonly editing = signal<PlatformManager | null>(null);
  /** The temporary password just made, kept only while it is on the screen. */
  protected readonly temporary = signal<{ name: string; password: string } | null>(null);
  protected readonly editErrors = signal<FieldErrors>({});
  protected readonly selectedPlan = signal<number | null>(null);
  protected readonly statusNames = centreStatusNames;

  protected readonly details = this.fb.group({ name: '', phone: '', address: '' });
  protected readonly domain = this.fb.group({ hostName: '' });
  protected readonly manager = this.fb.group({ fullName: '', email: '', phone: '', password: '' });

  protected readonly managerEdit = this.fb.group({ fullName: '', email: '', phone: '' });

  constructor() {
    // Leaving the managers' tab, by any way, drops a temporary password shown there.
    effect(() => {
      this.current();
      this.temporary.set(null);
    });
  }

  ngOnInit(): void {
    if (this.readOnly()) {
      this.details.disable();
    }
    this.api.centre(this.id).subscribe({
      next: (centre) => this.show(centre),
      error: (error: unknown) => this.loadError.set(readApiFailure(error).general),
    });
    this.api.plans().subscribe({ next: (plans) => this.plans.set(plans), error: () => undefined });
  }

  protected plan(code: string): string {
    return planName(code);
  }

  /** Out of the address once open, so a reload or another tab does not open it again. */
  protected renewOpened(): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { renew: null },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  saveDetails(c: PlatformCentre): void {
    const value = this.details.getRawValue();
    if (!value.name.trim()) {
      this.detailErrors.set({ name: ['required'] });
      return;
    }
    this.run(
      this.api.update(c.id, {
        name: value.name,
        phone: value.phone.trim() || null,
        address: value.address.trim() || null,
      }),
      this.detailErrors,
    );
  }

  async suspend(c: PlatformCentre): Promise<void> {
    const ok = await this.confirm.ask(
      `إيقاف ${c.name}؟ لن يتمكن أحد من استخدام السنتر حتى يتم تفعيله مرة أخرى.`,
      'إيقاف السنتر',
    );
    if (ok) {
      this.run(this.api.setStatus(c.id, 2));
    }
  }

  activate(c: PlatformCentre): void {
    this.run(this.api.setStatus(c.id, 1));
  }

  async changePlan(c: PlatformCentre, planId: number): Promise<void> {
    const target = this.plans().find((p) => p.id === planId);
    const ok = await this.confirm.ask(
      `نقل ${c.name} إلى الخطة ${target ? planName(target.code) : ''}؟`,
      'تغيير الخطة',
    );
    if (ok) {
      this.run(this.api.setPlan(c.id, planId));
    }
  }

  addDomain(c: PlatformCentre): void {
    const hostName = this.domain.getRawValue().hostName.trim();
    if (!hostName) {
      this.domainErrors.set({ hostName: ['required'] });
      return;
    }
    this.run(this.api.addDomain(c.id, hostName), this.domainErrors, () => this.domain.reset());
  }

  makePrimary(c: PlatformCentre, d: PlatformDomain): void {
    this.run(this.api.setPrimaryDomain(c.id, d.id));
  }

  async removeDomain(c: PlatformCentre, d: PlatformDomain): Promise<void> {
    const ok = await this.confirm.ask(
      `حذف النطاق ${d.hostName}؟ لن يفتح السنتر من هذا النطاق بعد الآن.`,
      'حذف',
    );
    if (ok) {
      this.run(this.api.removeDomain(c.id, d.id));
    }
  }

  addManager(c: PlatformCentre): void {
    const value = this.manager.getRawValue();
    const local = this.missingDetails(value);
    if (!value.password) {
      local['password'] = ['required'];
    }
    this.temporary.set(null);
    this.managerDone.set(null);
    this.managerError.set(null);
    this.managerErrors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }

    this.busy.set(true);
    this.api
      .addManager(c.id, {
        fullName: value.fullName,
        email: value.email.trim() || null,
        phone: value.phone.trim() || null,
        password: value.password,
      })
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.manager.reset();
          this.managerDone.set('تمت إضافة المدير.');
          this.reload();
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          this.managerErrors.set(failure.fields);
          this.managerError.set(failure.general);
        },
      });
  }

  editManager(m: PlatformManager): void {
    this.temporary.set(null);
    this.managerDone.set(null);
    this.managerError.set(null);
    this.editErrors.set({});
    this.managerEdit.setValue({
      fullName: m.fullName,
      email: m.email ?? '',
      phone: m.phone ?? '',
    });
    this.editing.set(m);
  }

  saveManager(c: PlatformCentre, m: PlatformManager): void {
    const value = this.managerEdit.getRawValue();
    const local = this.missingDetails(value);
    this.editErrors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }
    this.changeManager(
      this.api.updateManager(c.id, m.id, {
        fullName: value.fullName.trim(),
        email: value.email.trim() || null,
        phone: value.phone.trim() || null,
      }),
      `تم حفظ بيانات ${value.fullName.trim()}.`,
      this.editErrors,
    );
  }

  async toggleManager(c: PlatformCentre, m: PlatformManager): Promise<void> {
    if (
      m.isActive &&
      !(await this.confirm.ask(
        `إيقاف حساب ${m.fullName}؟ لن يستطيع الدخول، وتنتهي جلساته المفتوحة خلال دقيقتين.${this.lastManagerNote(c, m)}`,
        'إيقاف',
      ))
    ) {
      return;
    }
    this.changeManager(
      this.api.setManagerActive(c.id, m.id, !m.isActive),
      m.isActive ? `تم إيقاف حساب ${m.fullName}.` : `تم تفعيل حساب ${m.fullName}.`,
    );
  }

  async resetManager(c: PlatformCentre, m: PlatformManager): Promise<void> {
    const ok = await this.confirm.ask(
      `إعادة تعيين كلمة مرور ${m.fullName}؟ ستظهر لك كلمة مرور مؤقتة جديدة، ولن تعمل كلمته الحالية، وتنتهي جلساته المفتوحة خلال دقيقتين.`,
      'إعادة التعيين',
    );
    if (!ok) {
      return;
    }
    this.editing.set(null);
    this.temporary.set(null);
    this.managerDone.set(null);
    this.managerError.set(null);
    this.busy.set(true);
    this.api.resetManagerPassword(c.id, m.id).subscribe({
      next: ({ password }) => {
        this.busy.set(false);
        this.temporary.set({ name: m.fullName, password });
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.managerError.set(failureText(error));
      },
    });
  }

  async deleteManager(c: PlatformCentre, m: PlatformManager): Promise<void> {
    const ok = await this.confirm.ask(
      `حذف حساب ${m.fullName} نهائيًا؟ لا يمكن التراجع عن الحذف.${this.lastManagerNote(c, m)}`,
      'حذف',
    );
    if (ok) {
      this.changeManager(this.api.deleteManager(c.id, m.id), `تم حذف حساب ${m.fullName}.`);
    }
  }

  async makeOwner(c: PlatformCentre, m: PlatformManager): Promise<void> {
    const ok = await this.confirm.ask(
      `جعل ${m.fullName} المدير الماستر الأساسي للسنتر؟ المدير الأساسي الحالي يبقى مديرًا ماستر.`,
      'تأكيد',
    );
    if (ok) {
      this.changeManager(
        this.api.setManagerOwner(c.id, m.id),
        `أصبح ${m.fullName} المدير الماستر الأساسي.`,
      );
    }
  }

  /** Warns before the centre is left with nobody to manage it. */
  private lastManagerNote(c: PlatformCentre, m: PlatformManager): string {
    return m.isActive && !c.managers.some((other) => other.isActive && other.id !== m.id)
      ? ' هذا آخر مدير نشط، ولن يدير السنتر أحد حتى تضيف مديرًا أو تفعّله.'
      : '';
  }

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

  private changeManager(
    request: Observable<PlatformCentre>,
    message: string,
    fieldErrors?: WritableSignal<FieldErrors>,
  ): void {
    this.managerDone.set(null);
    this.run(
      request,
      fieldErrors,
      () => {
        this.editing.set(null);
        this.managerDone.set(message);
      },
      this.managerError,
    );
  }

  /** Runs a change that answers with the centre; shows field errors in the given form, if any. */
  private run(
    request: Observable<PlatformCentre>,
    fieldErrors?: WritableSignal<FieldErrors>,
    done?: () => void,
    general: WritableSignal<string | null> = this.actionError,
  ): void {
    this.busy.set(true);
    this.temporary.set(null);
    general.set(null);
    fieldErrors?.set({});
    request.subscribe({
      next: (centre) => {
        this.busy.set(false);
        this.show(centre);
        done?.();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        // An error about the row itself ("id") has no field to sit under.
        if (fieldErrors && Object.keys(failure.fields).some((field) => field !== 'id')) {
          fieldErrors.set(failure.fields);
        } else {
          general.set(failureText(error));
        }
      },
    });
  }

  private reload(): void {
    this.api
      .centre(this.id)
      .subscribe({ next: (centre) => this.show(centre), error: () => undefined });
  }

  private show(centre: PlatformCentre): void {
    this.centre.set(centre);
    this.selectedPlan.set(centre.planId);
    this.details.setValue({
      name: centre.name,
      phone: centre.phone ?? '',
      address: centre.address ?? '',
    });
  }

  /**
   * Opens a tab by changing the address. Leaving a tab drops its unsaved edits, so the page's
   * leave guard asks first; it runs on `?tab=` changes too, back/forward included.
   */
  protected open(tab: CentreTab): void {
    if (tab === this.current()) {
      return;
    }
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { tab: tab === 'details' ? null : tab },
      queryParamsHandling: 'merge',
    });
  }

  /**
   * Arrow keys (left is next, as the page reads right to left), Home and End move the focus
   * along the tabs; Enter or Space opens the focused one.
   */
  protected moveFocus(event: KeyboardEvent): void {
    const tabs = (event.currentTarget as HTMLElement).querySelectorAll<HTMLElement>('[role="tab"]');
    const list = Array.from(tabs);
    const at = list.indexOf(event.target as HTMLElement);
    if (at < 0) {
      return;
    }
    const next =
      event.key === 'ArrowLeft'
        ? at + 1
        : event.key === 'ArrowRight'
          ? at - 1
          : event.key === 'Home'
            ? 0
            : event.key === 'End'
              ? list.length - 1
              : null;
    if (next === null) {
      return;
    }
    event.preventDefault();
    list[(next + list.length) % list.length].focus();
  }
}
