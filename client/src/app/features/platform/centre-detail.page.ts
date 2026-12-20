import { CardLabelsDirective } from '../../shared/card-labels';
import { DOCUMENT } from '@angular/common';
import { Component, OnInit, WritableSignal, inject, signal, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { PlatformApi } from '../../core/api/platform.api';
import { PlatformCentre, PlatformDomain, PlatformPlan } from '../../core/api/models';
import { ConfirmService } from '../../shared/confirm';
import { FieldErrors, failureText, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { centreStatusNames, planName } from '../../shared/format';
import { AuditTrailComponent } from '../../shared/audit-trail';
import { BrandingEditorComponent } from '../../shared/branding-editor';
import { FeaturesEditorComponent } from '../../shared/features-editor';
import { LimitsEditorComponent } from '../../shared/limits-editor';
import { HasUnsavedChanges } from '../../shared/unsaved-changes';

/** One centre: its details, plan, status, domains and managers. */
@Component({
  selector: 'app-platform-centre-detail-page',
  imports: [
    CardLabelsDirective,
    ReactiveFormsModule,
    RouterLink,
    FieldErrorsComponent,
    AuditTrailComponent,
    BrandingEditorComponent,
    FeaturesEditorComponent,
    LimitsEditorComponent,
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
        <div class="actions">
          @if (c.status === 1) {
            <button type="button" class="danger" [disabled]="busy()" (click)="suspend(c)">
              إيقاف السنتر
            </button>
          } @else {
            <button type="button" [disabled]="busy()" (click)="activate(c)">تفعيل السنتر</button>
          }
        </div>
      </div>
      @if (actionError(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      <nav class="section-nav" aria-label="أقسام صفحة السنتر">
        @for (section of sections; track section.id) {
          <button type="button" class="quiet" (click)="jumpTo(section.id)">
            {{ section.label }}
          </button>
        }
      </nav>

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
          <div class="actions">
            <button type="submit" [disabled]="busy()">حفظ البيانات</button>
          </div>
        </form>
      </section>

      <section class="card" aria-labelledby="plan-title">
        <h2 id="plan-title">الخطة</h2>
        <p>
          الخطة الحالية: <strong>{{ plan(c.planCode) }}</strong>
        </p>
        <div class="field">
          <label for="centre-plan">تغيير الخطة</label>
          <select id="centre-plan" (change)="selectedPlan.set(+$any($event.target).value)">
            @for (p of plans(); track p.id) {
              <option [value]="p.id" [selected]="p.id === selectedPlan()">
                {{ plan(p.code) }}
              </option>
            }
          </select>
        </div>
        <p class="muted">
          اختيارات السنتر للمميزات تبقى محفوظة؛ المميزات خارج الخطة الجديدة تتوقف تلقائيًا.
        </p>
        <div class="actions">
          <button
            type="button"
            [disabled]="busy() || selectedPlan() === c.planId"
            (click)="changePlan(c, selectedPlan()!)"
          >
            حفظ الخطة
          </button>
        </div>
      </section>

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
                  @if (!d.isPrimary) {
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
      </section>

      <section class="card" aria-labelledby="managers-title">
        <h2 id="managers-title">المديرون</h2>
        <table appCardLabels class="data">
          <thead>
            <tr>
              <th scope="col">الاسم</th>
              <th scope="col">الدخول</th>
              <th scope="col">الحالة</th>
            </tr>
          </thead>
          <tbody>
            @for (m of c.managers; track m.id) {
              <tr>
                <td>{{ m.fullName }}</td>
                <td dir="ltr">{{ m.email ?? m.phone }}</td>
                <td>{{ m.isActive ? 'نشط' : 'موقوف' }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="3">لا يوجد مدير بعد.</td>
              </tr>
            }
          </tbody>
        </table>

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
              <input id="manager-email" formControlName="email" dir="ltr" autocomplete="off" />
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
            أرسل كلمة المرور المؤقتة للمدير بطريقة آمنة، واطلب منه تغييرها بعد أول دخول.
          </p>
          @if (managerAdded()) {
            <p class="status success" role="status">تمت إضافة المدير.</p>
          }
          <div class="actions">
            <button type="submit" [disabled]="busy()">إضافة المدير</button>
          </div>
        </form>
      </section>

      <app-features-editor [centreId]="c.id" [planCode]="c.planCode" />

      <app-limits-editor [centreId]="c.id" />

      <app-branding-editor [centreId]="c.id" [name]="c.name" />

      <section class="card" aria-labelledby="audit-title">
        <h2 id="audit-title">سجل العمليات</h2>
        <app-audit-trail [centreId]="c.id" />
      </section>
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

  private readonly document = inject(DOCUMENT);
  private readonly api = inject(PlatformApi);
  private readonly confirm = inject(ConfirmService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  /** The page is long: a row of shortcuts to each section, the centre's look among them. */
  protected readonly sections = [
    { id: 'details-title', label: 'البيانات' },
    { id: 'plan-title', label: 'الخطة' },
    { id: 'domains-title', label: 'النطاقات' },
    { id: 'managers-title', label: 'المديرون' },
    { id: 'features-title', label: 'المميزات' },
    { id: 'limits-title', label: 'الحدود' },
    { id: 'branding-title', label: 'الشكل' },
    { id: 'audit-title', label: 'سجل العمليات' },
  ];

  protected readonly centre = signal<PlatformCentre | null>(null);
  protected readonly plans = signal<PlatformPlan[]>([]);
  protected readonly busy = signal(false);
  protected readonly loadError = signal<string | null>(null);
  protected readonly actionError = signal<string | null>(null);
  protected readonly detailErrors = signal<FieldErrors>({});
  protected readonly domainErrors = signal<FieldErrors>({});
  protected readonly managerErrors = signal<FieldErrors>({});
  protected readonly managerAdded = signal(false);
  protected readonly selectedPlan = signal<number | null>(null);
  protected readonly statusNames = centreStatusNames;

  protected readonly details = this.fb.group({ name: '', phone: '', address: '' });
  protected readonly domain = this.fb.group({ hostName: '' });
  protected readonly manager = this.fb.group({ fullName: '', email: '', phone: '', password: '' });

  ngOnInit(): void {
    this.api.centre(this.id).subscribe({
      next: (centre) => this.show(centre),
      error: (error: unknown) => this.loadError.set(readApiFailure(error).general),
    });
    this.api.plans().subscribe({ next: (plans) => this.plans.set(plans), error: () => undefined });
  }

  protected plan(code: string): string {
    return planName(code);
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
    const local: FieldErrors = {};
    if (!value.fullName.trim()) {
      local['fullName'] = ['required'];
    }
    if (!value.email.trim() && !value.phone.trim()) {
      local['email'] = ['required'];
    }
    if (!value.password) {
      local['password'] = ['required'];
    }
    this.managerAdded.set(false);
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
          this.managerAdded.set(true);
          this.reload();
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          this.managerErrors.set(failure.fields);
          this.actionError.set(failure.general);
        },
      });
  }

  /** Runs a change that answers with the centre; shows field errors in the given form, if any. */
  private run(
    request: Observable<PlatformCentre>,
    fieldErrors?: WritableSignal<FieldErrors>,
    done?: () => void,
  ): void {
    this.busy.set(true);
    this.actionError.set(null);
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
        if (fieldErrors && Object.keys(failure.fields).length > 0) {
          fieldErrors.set(failure.fields);
        } else {
          this.actionError.set(failureText(error));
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

  protected jumpTo(id: string): void {
    this.document.getElementById(id)?.scrollIntoView?.({ behavior: 'smooth', block: 'start' });
  }
}
