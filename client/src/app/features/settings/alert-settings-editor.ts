import {
  ChangeDetectionStrategy,
  Component,
  OnInit,
  computed,
  inject,
  signal,
} from '@angular/core';
import { AlertSettings, AlertsApi } from '../../core/api/alerts.api';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { readApiFailure } from '../../shared/errors';

const upTo = (from: number, to: number) =>
  Array.from({ length: to - from + 1 }, (_, i) => from + i);

/** When the bell in the top bar speaks up. */
@Component({
  selector: 'app-alert-settings-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="card" aria-labelledby="alert-settings-title">
      <h2 id="alert-settings-title">التنبيهات</h2>
      <p class="muted">
        الجرس اللي فوق بيجمع اللي محتاج متابعة: غياب متتالي، وفلوس لسه باقية من اشتراكات الشهر،
        ومجموعات قربت تكتمل، وقرب السنتر من الحد المسموح. كل واحد يشوف اللي صلاحياته تفتحه، ولو أخفى
        تنبيه يرجع له لما يحصل جديد.
      </p>

      @if (draft(); as d) {
        <form class="form-grid" (submit)="$event.preventDefault(); save(d)" novalidate>
          @if (attendance()) {
            <div class="field">
              <label for="alert-absences">نبّه لما الطالب يغيب كام حصة ورا بعض بدون عذر</label>
              <select
                id="alert-absences"
                (change)="change({ absencesInARow: +$any($event.target).value })"
              >
                @for (n of absences; track n) {
                  <option [value]="n" [selected]="n === d.absencesInARow">{{ n }}</option>
                }
              </select>
            </div>
          }
          @if (billing()) {
            <div class="field">
              <label for="alert-day">نبّه بالباقي من اشتراكات الشهر بعد يوم</label>
              <select id="alert-day" (change)="change({ dueAfterDay: +$any($event.target).value })">
                @for (n of days; track n) {
                  <option [value]="n" [selected]="n === d.dueAfterDay">{{ n }}</option>
                }
              </select>
            </div>
          }
          @if (attendance() || billing()) {
            <div class="actions">
              <button type="submit" [disabled]="busy() || !dirty()">حفظ إعدادات التنبيهات</button>
            </div>
          }
        </form>
      }

      @if (status(); as message) {
        <p class="status" role="status">{{ message }}</p>
      }
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
    </section>
  `,
})
export class AlertSettingsEditorComponent implements OnInit {
  private readonly api = inject(AlertsApi);
  private readonly centres = inject(CentreService);

  protected readonly absences = upTo(2, 10);
  protected readonly days = upTo(1, 28);
  protected readonly attendance = computed(() => this.centres.hasFeature(Feature.attendance));
  protected readonly billing = computed(() => this.centres.hasFeature(Feature.billing));

  private readonly saved = signal<AlertSettings | null>(null);
  protected readonly draft = signal<AlertSettings | null>(null);
  protected readonly busy = signal(false);
  protected readonly status = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly dirty = computed(() => {
    const [saved, draft] = [this.saved(), this.draft()];
    return (
      saved?.absencesInARow !== draft?.absencesInARow || saved?.dueAfterDay !== draft?.dueAfterDay
    );
  });

  ngOnInit(): void {
    this.api.settings().subscribe({
      next: (settings) => this.take(settings),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  protected change(part: Partial<AlertSettings>): void {
    this.status.set(null);
    this.draft.update((draft) => draft && { ...draft, ...part });
  }

  protected save(settings: AlertSettings): void {
    this.busy.set(true);
    this.status.set(null);
    this.error.set(null);
    this.api.saveSettings(settings).subscribe({
      next: (saved) => {
        this.busy.set(false);
        this.take(saved);
        this.status.set('تم حفظ إعدادات التنبيهات.');
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(readApiFailure(error).general);
      },
    });
  }

  private take(settings: AlertSettings): void {
    this.saved.set(settings);
    this.draft.set(settings);
  }
}
