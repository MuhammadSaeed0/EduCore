import { Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { PlatformApi } from '../../core/api/platform.api';
import { PlatformPlan } from '../../core/api/models';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { planName } from '../../shared/format';

/** A new centre: identifier, name, first domain and plan. */
@Component({
  selector: 'app-platform-centre-new-page',
  imports: [ReactiveFormsModule, RouterLink, FieldErrorsComponent],
  template: `
    <h1>سنتر جديد</h1>
    <form class="card" [formGroup]="form" (ngSubmit)="save()" novalidate>
      <div class="form-grid">
        <div class="field wide">
          <label for="centre-name">اسم السنتر</label>
          <input id="centre-name" formControlName="name" maxlength="150" autocomplete="off" />
          <app-field-errors [errors]="errors()" field="name" />
        </div>
        <div class="field">
          <label for="centre-slug">المعرّف</label>
          <input
            id="centre-slug"
            formControlName="slug"
            maxlength="63"
            dir="ltr"
            autocomplete="off"
            placeholder="alnoor"
          />
          <p class="muted">حروف إنجليزية صغيرة وأرقام وشرطة. لا يمكن تغييره بعد الإنشاء.</p>
          <app-field-errors [errors]="errors()" field="slug" />
        </div>
        <div class="field">
          <label for="centre-host">النطاق الأول</label>
          <input
            id="centre-host"
            formControlName="hostName"
            maxlength="253"
            dir="ltr"
            autocomplete="off"
            placeholder="alnoor.com"
          />
          <app-field-errors [errors]="errors()" field="hostName" />
        </div>
        <div class="field">
          <label for="centre-plan">الخطة</label>
          <select id="centre-plan" formControlName="planId">
            @for (p of plans(); track p.id) {
              <option [ngValue]="p.id">{{ plan(p.code) }}</option>
            }
          </select>
          <app-field-errors [errors]="errors()" field="planId" />
        </div>
        <div class="field">
          <label for="centre-phone">التليفون</label>
          <input id="centre-phone" formControlName="phone" dir="ltr" inputmode="tel" />
          <app-field-errors [errors]="errors()" field="phone" />
        </div>
        <div class="field wide">
          <label for="centre-address">العنوان</label>
          <input id="centre-address" formControlName="address" maxlength="300" />
          <app-field-errors [errors]="errors()" field="address" />
        </div>
      </div>

      @if (general(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }

      <div class="actions">
        <button type="submit" [disabled]="busy()">إنشاء السنتر</button>
        <a class="button secondary" routerLink="/centres">إلغاء</a>
      </div>
    </form>
  `,
})
export class PlatformCentreNewPage implements OnInit {
  private readonly api = inject(PlatformApi);
  private readonly router = inject(Router);

  protected readonly plans = signal<PlatformPlan[]>([]);
  protected readonly busy = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({
    name: '',
    slug: '',
    hostName: '',
    planId: 1,
    phone: '',
    address: '',
  });

  ngOnInit(): void {
    this.api.plans().subscribe({
      next: (plans) => this.plans.set(plans),
      error: (error: unknown) => this.general.set(readApiFailure(error).general),
    });
  }

  protected plan(code: string): string {
    return planName(code);
  }

  save(): void {
    if (this.busy()) {
      return;
    }
    const value = this.form.getRawValue();
    const local: FieldErrors = {};
    for (const field of ['name', 'slug', 'hostName'] as const) {
      if (!value[field].trim()) {
        local[field] = ['required'];
      }
    }
    this.errors.set(local);
    this.general.set(null);
    if (Object.keys(local).length > 0) {
      return;
    }

    this.busy.set(true);
    this.api
      .create({
        name: value.name,
        slug: value.slug.trim(),
        hostName: value.hostName.trim(),
        planId: value.planId,
        phone: value.phone.trim() || null,
        address: value.address.trim() || null,
      })
      .subscribe({
        next: (centre) => {
          this.busy.set(false);
          void this.router.navigate(['/centres', centre.id]);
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
