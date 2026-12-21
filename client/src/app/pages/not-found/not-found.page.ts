import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { FeaturesApi } from '../../core/api/features.api';
import { CentreFeatures } from '../../core/api/models';
import { featureNames } from '../../core/features';
import { planName } from '../../shared/format';

/**
 * Why a screen's features are off, as far as a manager can act on it: switched off in
 * settings, switched by the platform only, or not in the centre's plan at all.
 */
type OffReason = 'switched-off' | 'platform' | 'not-in-plan';

/**
 * What a signed-in user sees instead of a screen: an address that matches no screen, or a
 * screen whose feature is off for this centre. The address bar keeps what was typed, so the
 * user can see what went wrong and correct it. A manager is told whether the feature is only
 * switched off, so it can be switched on in settings, or is not in the centre's plan.
 */
@Component({
  selector: 'app-not-found-page',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink],
  template: `
    <section class="card not-found" aria-labelledby="not-found-title">
      @if (reason() === 'feature') {
        @switch (offReason()) {
          @case ('not-in-plan') {
            <h1 id="not-found-title">{{ subject() }} ليست ضمن خطة السنتر</h1>
            <p>
              خطة السنتر الحالية هي {{ planText() }}. لإضافة الميزة، تواصل مع إدارة المنصة لتغيير
              الخطة.
            </p>
            <p class="actions"><a class="button" routerLink="/">الرئيسية</a></p>
          }
          @case ('platform') {
            <h1 id="not-found-title">{{ subject() }} غير مفعّلة</h1>
            <p>إدارة المنصة هي التي تشغّل هذه الميزة. تواصل معها لتشغيلها.</p>
            <p class="actions"><a class="button" routerLink="/">الرئيسية</a></p>
          }
          @default {
            <h1 id="not-found-title">{{ subject() }} غير مفعّلة</h1>
            @if (auth.isManager()) {
              @if (offReason() === 'switched-off') {
                <p>الميزة ضمن خطة السنتر لكنها مقفولة. يمكنك تشغيلها من الإعدادات، في المميزات.</p>
              } @else {
                <p>يمكنك مراجعة مميزات خطة السنتر وتشغيلها من الإعدادات.</p>
              }
              <p class="actions">
                <a class="button" routerLink="/settings">الإعدادات</a>
                <a routerLink="/">الرئيسية</a>
              </p>
            } @else {
              <p>اطلب من مدير السنتر تشغيلها من الإعدادات.</p>
              <p class="actions"><a class="button" routerLink="/">الرئيسية</a></p>
            }
          }
        }
      } @else {
        <h1 id="not-found-title">الصفحة غير موجودة</h1>
        <p>لا توجد صفحة بهذا العنوان. ربما تغير الرابط أو كُتب بشكل خاطئ.</p>
        <p class="actions"><a class="button" routerLink="/">الرئيسية</a></p>
      }
    </section>
  `,
})
export class NotFoundPage {
  protected readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);

  /** From the route's data: "feature" when the screen exists but its feature is off. */
  protected readonly reason = (): 'missing' | 'feature' =>
    this.route.snapshot.data['reason'] === 'feature' ? 'feature' : 'missing';

  /** The features that are off, from `?feature=a,b`. */
  private readonly missing: string[] = (this.route.snapshot.queryParamMap.get('feature') ?? '')
    .split(',')
    .filter((key) => key !== '');

  /** The centre's plan and features; read for managers only, who can act on them. */
  private readonly plan = signal<CentreFeatures | null>(null);

  /** "سجل العمليات" for one known feature, otherwise "هذه الميزة". */
  protected readonly subject = computed(() =>
    this.missing.length === 1 && featureNames[this.missing[0]]
      ? `ميزة ${featureNames[this.missing[0]]}`
      : 'هذه الميزة',
  );

  protected readonly planText = computed(() => {
    const plan = this.plan();
    return plan ? `«${planName(plan.planCode)}»` : '';
  });

  /** Null until the plan is read, or when it cannot be told. */
  protected readonly offReason = computed<OffReason | null>(() => {
    const plan = this.plan();
    const states = plan?.features.filter((f) => this.missing.includes(f.key)) ?? [];
    if (states.length === 0 || states.length !== this.missing.length) {
      return null;
    }
    if (states.some((f) => !f.inPlan || !f.isAvailable)) {
      return 'not-in-plan';
    }
    return states.some((f) => f.platformOnly) ? 'platform' : 'switched-off';
  });

  constructor() {
    if (this.reason() === 'feature' && this.auth.isManager() && this.missing.length > 0) {
      inject(FeaturesApi)
        .list()
        .subscribe({ next: (plan) => this.plan.set(plan), error: () => {} });
    }
  }
}
