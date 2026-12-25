import { CardLabelsDirective } from './card-labels';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FeaturesApi } from '../core/api/features.api';
import { CentreFeatures, FeatureState } from '../core/api/models';
import { CentreService } from '../core/centre.service';
import { featureNames } from '../core/features';
import { failureText } from './errors';
import { planName } from './format';

let editorCount = 0;

/**
 * The centre's plan and its features, switched on or off within the plan: by the signed-in
 * manager for their own centre, or with `centreId` by a platform admin for any centre.
 */
@Component({
  imports: [CardLabelsDirective],
  selector: 'app-features-editor',
  template: `
    <section class="card" aria-labelledby="features-title">
      <h2 id="features-title">المميزات</h2>
      @if (plan(); as p) {
        <p>
          خطة السنتر: <strong>{{ planLabel(p.planCode) }}</strong>
        </p>
      }
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      <table appCardLabels class="data">
        <thead>
          <tr>
            <th scope="col">الميزة</th>
            <th scope="col">الحالة</th>
          </tr>
        </thead>
        <tbody>
          @for (f of visible(); track f.key) {
            <tr [attr.data-key]="f.key">
              <td [id]="ids + '-' + f.key">{{ name(f.key) }}</td>
              <td>
                @if (!f.isAvailable) {
                  <span class="badge">قريبًا</span>
                } @else if (!f.inPlan) {
                  <span class="badge">غير متاحة في خطة السنتر</span>
                } @else {
                  <!-- Named after the feature; the state stays its own text. -->
                  <label>
                    <input
                      type="checkbox"
                      [attr.aria-labelledby]="ids + '-' + f.key"
                      [checked]="f.isEnabled"
                      [disabled]="readOnly()"
                      [attr.aria-disabled]="busy() || null"
                      (change)="toggle(f, $any($event.target))"
                    />
                    {{ f.isEnabled ? 'مفعلة' : 'غير مفعلة' }}
                  </label>
                }
              </td>
            </tr>
          }
        </tbody>
      </table>
    </section>
  `,
})
export class FeaturesEditorComponent {
  /** Prefix for the name cells, so two editors on one page never share an id. */
  protected readonly ids = `feature-${++editorCount}`;

  private readonly api = inject(FeaturesApi);
  private readonly centres = inject(CentreService);

  /** A centre on the platform site; leave out for the signed-in manager's own centre. */
  readonly centreId = input<number | null>(null);
  /** The centre's plan on the platform site; the list reloads when it changes. */
  readonly planCode = input<string | null>(null);
  /** A view-only platform account: the switches show their state and change nothing. */
  readonly readOnly = input(false);

  protected readonly plan = signal<CentreFeatures | null>(null);
  /**
   * Features only the platform switches have their own place (the design switcher sits with the
   * designs in the appearance editor), so they are left out here.
   */
  protected readonly visible = computed(() =>
    (this.plan()?.features ?? []).filter((f) => !f.platformOnly),
  );
  protected readonly planLabel = planName;
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      this.centreId();
      this.planCode();
      untracked(() => this.load());
    });
  }

  protected name(key: string): string {
    return featureNames[key] ?? key;
  }

  /**
   * While a save is under way the switches stay focusable (a disabled box
   * would drop keyboard focus to the page), so a second press is put back.
   */
  protected toggle(feature: FeatureState, box: HTMLInputElement): void {
    if (this.busy() || this.readOnly()) {
      box.checked = !box.checked;
      return;
    }
    const enabled = box.checked;
    this.busy.set(true);
    this.error.set(null);
    this.api.set(feature.key, enabled, this.centreId()).subscribe({
      next: () => {
        this.busy.set(false);
        this.load();
        if (this.centreId() === null) {
          this.centres.refresh().subscribe();
        }
      },
      error: (error: unknown) => {
        // The box shows the click, not the saved state; put it back.
        box.checked = !enabled;
        this.busy.set(false);
        this.error.set(failureText(error));
        this.load();
      },
    });
  }

  private load(): void {
    this.api.list(this.centreId()).subscribe({
      next: (plan) => this.plan.set(plan),
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }
}
