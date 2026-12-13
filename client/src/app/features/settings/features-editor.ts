import { Component, OnInit, inject, signal } from '@angular/core';
import { FeaturesApi } from '../../core/api/features.api';
import { CentreFeatures, FeatureState } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { featureNames } from '../../core/features';
import { failureText } from '../../shared/errors';

/** The centre's plan and its features; the manager switches the plan's features on or off. */
@Component({
  selector: 'app-features-editor',
  template: `
    <section class="card" aria-labelledby="features-title">
      <h2 id="features-title">المميزات</h2>
      @if (plan(); as p) {
        <p>
          خطة السنتر: <strong>{{ p.planName }}</strong>
        </p>
      }
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      <table class="data">
        <thead>
          <tr>
            <th scope="col">الميزة</th>
            <th scope="col">الحالة</th>
          </tr>
        </thead>
        <tbody>
          @for (f of plan()?.features ?? []; track f.key) {
            <tr [attr.data-key]="f.key">
              <td>{{ name(f.key) }}</td>
              <td>
                @if (!f.isAvailable) {
                  <span class="badge">قريبًا</span>
                } @else if (!f.inPlan) {
                  <span class="badge">غير متاحة في خطتك</span>
                } @else {
                  <label>
                    <input
                      type="checkbox"
                      [checked]="f.isEnabled"
                      [disabled]="busy()"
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
export class FeaturesEditorComponent implements OnInit {
  private readonly api = inject(FeaturesApi);
  private readonly centres = inject(CentreService);

  protected readonly plan = signal<CentreFeatures | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  protected name(key: string): string {
    return featureNames[key] ?? key;
  }

  protected toggle(feature: FeatureState, box: HTMLInputElement): void {
    const enabled = box.checked;
    this.busy.set(true);
    this.error.set(null);
    this.api.set(feature.key, enabled).subscribe({
      next: () => {
        this.busy.set(false);
        this.load();
        this.centres.refresh().subscribe();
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
    this.api.list().subscribe({
      next: (plan) => this.plan.set(plan),
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }
}
