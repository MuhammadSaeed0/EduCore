import { CardLabelsDirective } from './card-labels';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { LimitInput, LimitState, LimitsApi } from '../core/api/limits.api';
import { FieldErrors, errorMessage, failureText, readApiFailure } from './errors';

const numbers = new Intl.NumberFormat('ar-EG-u-nu-latn');

interface Draft {
  value: string;
  isUnlimited: boolean;
}

/**
 * How much of each limit a centre uses. With `centreId` (the platform site) each limit can be
 * changed or made unlimited; without it (the centre's own settings) the list is read-only.
 */
@Component({
  imports: [CardLabelsDirective],
  selector: 'app-limits-editor',
  template: `
    <section class="card" aria-labelledby="limits-title">
      <h2 id="limits-title">الحدود</h2>
      @if (centreId() !== null) {
        <p class="muted">
          الحد يمنع إضافة عناصر جديدة فقط. تقليله تحت الاستخدام الحالي لا يحذف شيئًا، والتعديل والحذف
          مسموحان دائمًا. الرقم المختلف عن حد الخطة يبقى للسنتر حتى لو تغيرت خطته.
        </p>
      } @else {
        <p class="muted">هذه الحدود تحددها إدارة المنصة. للتغيير تواصل معها.</p>
      }
      @if (error(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
      @if (saved()) {
        <p class="status success" role="status">تم حفظ الحدود.</p>
      }
      <table appCardLabels class="data limits">
        <thead>
          <tr>
            <th scope="col">العنصر</th>
            <th scope="col">الاستخدام</th>
            <th scope="col">الحد</th>
            @if (editable()) {
              <th scope="col">بلا حد</th>
            }
          </tr>
        </thead>
        <tbody>
          @for (l of limits(); track l.key) {
            <tr [attr.data-key]="l.key">
              <td>{{ l.name }}</td>
              <td class="num">
                <span class="usage" [class.over]="isOver(l)">{{ usage(l) }}</span>
              </td>
              @if (editable()) {
                <td>
                  <input
                    type="number"
                    min="0"
                    max="1000000"
                    inputmode="numeric"
                    dir="ltr"
                    [attr.aria-label]="'حد ' + l.name"
                    [value]="draft(l.key).value"
                    [disabled]="draft(l.key).isUnlimited || busy()"
                    (input)="setValue(l.key, $any($event.target).value)"
                  />
                  @if (l.planValue !== null) {
                    <p class="muted plan-value">حد الخطة {{ format(l.planValue) }}</p>
                  }
                  @if (fieldError(l.key); as message) {
                    <p class="field-error">{{ message }}</p>
                  }
                  @if (warning(l); as message) {
                    <p class="status warning">{{ message }}</p>
                  }
                </td>
                <td>
                  <label>
                    <input
                      type="checkbox"
                      [checked]="draft(l.key).isUnlimited"
                      [disabled]="busy()"
                      (change)="setUnlimited(l.key, $any($event.target).checked)"
                    />
                    <span class="visually-hidden">{{ l.name }} </span>بلا حد
                  </label>
                </td>
              } @else {
                <td class="num">{{ l.isUnlimited ? 'بلا حد' : format(l.value!) }}</td>
              }
            </tr>
          }
        </tbody>
      </table>
      @if (editable()) {
        <div class="actions save-row">
          <button type="button" [disabled]="busy() || !dirty()" (click)="save()">حفظ الحدود</button>
        </div>
      }
    </section>
  `,
  styles: `
    .limits .num,
    .limits input[type='number'] {
      font-variant-numeric: tabular-nums;
    }
    .limits input[type='number'] {
      inline-size: 9rem;
    }
    .plan-value {
      margin: 0.25rem 0 0;
      font-size: 0.875rem;
    }
    .usage.over {
      color: var(--danger, #b3261e);
      font-weight: 600;
    }
    .status.warning {
      margin: 0.25rem 0 0;
      font-size: 0.875rem;
    }
  `,
})
export class LimitsEditorComponent {
  private readonly api = inject(LimitsApi);

  /** A centre on the platform site; leave out for the signed-in centre's own read-only view. */
  readonly centreId = input<number | null>(null);
  /** A view-only platform account: the limits show, without the inputs or the save button. */
  readonly readOnly = input(false);

  protected readonly editable = computed(() => this.centreId() !== null && !this.readOnly());
  protected readonly limits = signal<LimitState[]>([]);
  protected readonly drafts = signal<Record<string, Draft>>({});
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly saved = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly format = (n: number): string => numbers.format(n);

  protected readonly dirty = computed(() =>
    this.limits().some((l) => {
      const d = this.drafts()[l.key];
      return (
        d !== undefined &&
        (d.isUnlimited !== l.isUnlimited || (!d.isUnlimited && d.value !== String(l.value ?? '')))
      );
    }),
  );

  constructor() {
    effect(() => {
      this.centreId();
      untracked(() => this.load());
    });
  }

  hasUnsavedChanges(): boolean {
    return this.editable() && this.dirty();
  }

  protected draft(key: string): Draft {
    return this.drafts()[key] ?? { value: '', isUnlimited: true };
  }

  protected usage(l: LimitState): string {
    return l.isUnlimited
      ? this.format(l.usage)
      : `${this.format(l.usage)} / ${this.format(l.value!)}`;
  }

  protected isOver(l: LimitState): boolean {
    return !l.isUnlimited && l.value !== null && l.usage > l.value;
  }

  /** Lowering a limit under what is already used is allowed; say what that means. */
  protected warning(l: LimitState): string | null {
    const d = this.draft(l.key);
    const value = Number(d.value);
    if (d.isUnlimited || d.value === '' || !Number.isInteger(value) || value >= l.usage) {
      return null;
    }
    return `الاستخدام الحالي ${this.format(l.usage)} أكبر من الحد. لن يُحذف شيء، لكن لن تُضاف عناصر جديدة حتى يقل الاستخدام عن الحد.`;
  }

  protected fieldError(key: string): string | null {
    const codes = this.errors()[key];
    return codes?.length ? errorMessage(codes[0]) : null;
  }

  protected setValue(key: string, value: string): void {
    this.saved.set(false);
    this.drafts.update((all) => ({ ...all, [key]: { ...this.draft(key), value } }));
  }

  protected setUnlimited(key: string, isUnlimited: boolean): void {
    this.saved.set(false);
    this.drafts.update((all) => ({ ...all, [key]: { ...this.draft(key), isUnlimited } }));
  }

  protected save(): void {
    const centreId = this.centreId();
    if (centreId === null) {
      return;
    }
    const local: FieldErrors = {};
    const input: LimitInput[] = this.limits().map((l) => {
      const d = this.draft(l.key);
      const value = d.value.trim() === '' ? null : Number(d.value);
      if (!d.isUnlimited) {
        if (value === null) {
          local[l.key] = ['required'];
        } else if (!Number.isInteger(value) || value < 0 || value > 1_000_000) {
          local[l.key] = ['out_of_range'];
        }
      }
      return { key: l.key, value: d.isUnlimited ? null : value, isUnlimited: d.isUnlimited };
    });
    this.errors.set(local);
    this.error.set(null);
    this.saved.set(false);
    if (Object.keys(local).length > 0) {
      return;
    }

    this.busy.set(true);
    this.api.set(centreId, input).subscribe({
      next: (limits) => {
        this.busy.set(false);
        this.show(limits);
        this.saved.set(true);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.errors.set(failure.fields);
        this.error.set(Object.keys(failure.fields).length > 0 ? null : failureText(error));
      },
    });
  }

  private load(): void {
    this.api.list(this.centreId()).subscribe({
      next: (limits) => this.show(limits),
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }

  private show(limits: LimitState[]): void {
    this.limits.set(limits);
    this.drafts.set(
      Object.fromEntries(
        limits.map((l) => [
          l.key,
          { value: l.value === null ? '' : String(l.value), isUnlimited: l.isUnlimited },
        ]),
      ),
    );
  }
}
