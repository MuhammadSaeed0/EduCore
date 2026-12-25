import { Component, computed, inject, input, output, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { OfflineCode, OfflineCopyApi } from '../../core/api/offline-copy.api';
import {
  OfflineTerms,
  addMonths,
  customerMessage,
  customerNameMax,
  formatDeviceId,
  isDeviceId,
  issueCode,
  normalizeDeviceId,
  noteMax,
} from '../../core/offline-licence';
import { Clock, addDays } from '../../shared/clock';
import { CopyButton } from '../../shared/copy-button';
import { DateInput } from '../../shared/date-input';
import { FieldErrors, failureText, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { formatDate, formatLongDate } from '../../shared/format';

type Period = 'd14' | 'm1' | 'm3' | 'm6' | 'y1' | 'date' | 'none';

const periods: { value: Period; label: string }[] = [
  { value: 'd14', label: 'تجربة 14 يومًا' },
  { value: 'm1', label: 'شهر' },
  { value: 'm3', label: '3 شهور' },
  { value: 'm6', label: '6 شهور' },
  { value: 'y1', label: 'سنة' },
  { value: 'date', label: 'حتى تاريخ أختاره' },
  { value: 'none', label: 'بلا نهاية' },
];

/**
 * Makes an activation code with the open key. The code is shown only once the server has checked
 * and kept it, so every code a customer has is in the list.
 */
@Component({
  selector: 'app-offline-new-code',
  imports: [ReactiveFormsModule, CopyButton, DateInput, FieldErrorsComponent],
  template: `
    <section class="card" aria-labelledby="new-code-title">
      <h2 id="new-code-title">كود جديد</h2>
      <form class="new-code" [formGroup]="form" (ngSubmit)="make()" novalidate>
        <div class="field">
          <label for="code-name">اسم العميل</label>
          <input
            id="code-name"
            formControlName="name"
            [maxlength]="nameMax"
            autocomplete="off"
            placeholder="مثلًا: سنتر النور"
          />
          <small class="muted">يظهر داخل البرنامج عند العميل: «نسخة مرخصة لـ …».</small>
          <app-field-errors [errors]="errors()" field="name" />
        </div>

        <fieldset>
          <legend>الجهاز</legend>
          <div class="options">
            <label class="option">
              <input type="radio" formControlName="scope" value="device" />
              <span
                ><strong>جهاز واحد</strong
                ><small>يفتح على جهاز العميل فقط، فلا يعمل عند غيره لو أرسله.</small></span
              >
            </label>
            <label class="option">
              <input type="radio" formControlName="scope" value="any" />
              <span
                ><strong>أي جهاز</strong
                ><small>يفتح على أي جهاز، فيمكن مشاركته. استخدمه للتجربة فقط.</small></span
              >
            </label>
          </div>
        </fieldset>
        @if (form.controls.scope.value === 'device') {
          <div class="field">
            <label for="code-device">رقم جهاز العميل</label>
            <input
              id="code-device"
              class="mono"
              formControlName="device"
              dir="ltr"
              maxlength="24"
              autocomplete="off"
              spellcheck="false"
              placeholder="XXXX-XXXX-XXXX-XXXX"
            />
            @if (goodDevice(); as id) {
              <small class="device-good" role="status"
                >الرقم سليم: <bdi class="mono" dir="ltr">{{ id }}</bdi></small
              >
            } @else {
              <small class="muted">
                يجده العميل في أول شاشة من البرنامج تحت «رقم هذا الجهاز»، وبجانبه زر لنسخه.
              </small>
            }
            <app-field-errors [errors]="errors()" field="device" />
          </div>
        }

        <div class="form-grid">
          <div class="field">
            <label for="code-period">المدة</label>
            <select id="code-period" formControlName="period">
              @for (p of periods; track p.value) {
                <option [value]="p.value">{{ p.label }}</option>
              }
            </select>
            <small class="muted period-summary">{{ periodSummary() }}</small>
          </div>
          @if (form.controls.period.value === 'date') {
            <div class="field">
              <label for="code-until">آخر يوم يعمل فيه الكود</label>
              <app-date-input inputId="code-until" formControlName="until" [min]="clock.today()" />
              <app-field-errors [errors]="errors()" field="until" [overrides]="messages" />
            </div>
          }
        </div>

        <div class="field">
          <label for="code-note">ملاحظة (اختياري)</label>
          <input
            id="code-note"
            formControlName="note"
            [maxlength]="noteMax"
            autocomplete="off"
            placeholder="مثلًا: دفع 1500 جنيه"
          />
          <small class="muted">تظهر في القائمة هنا فقط، وليست داخل الكود.</small>
          <app-field-errors [errors]="errors()" field="note" />
        </div>
        @if (error(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        <div class="actions">
          <button type="submit" [disabled]="busy()">
            {{ busy() ? 'جاري عمل الكود…' : 'عمل الكود' }}
          </button>
        </div>
      </form>

      @if (made(); as m) {
        <div class="made" role="status">
          <h3>الكود جاهز</h3>
          <p>
            للعميل {{ m.name }}، على
            @if (m.device) {
              جهاز <bdi class="mono" dir="ltr">{{ deviceText(m.device) }}</bdi>،
            } @else {
              أي جهاز،
            }
            {{ m.expiresOn ? 'حتى ' + date(m.expiresOn) + '.' : 'بلا نهاية.' }}
          </p>
          <p class="code-box mono" dir="ltr">{{ m.code }}</p>
          <div class="actions">
            <app-copy-button
              class="copy-message"
              [text]="message()"
              label="نسخ رسالة للعميل"
              [secondary]="false"
            />
            <app-copy-button class="copy-code" [text]="m.code" label="نسخ الكود" />
          </div>
          <details>
            <summary>الرسالة التي تُنسخ للعميل</summary>
            <p class="message">{{ message() }}</p>
          </details>
        </div>
      }
    </section>
  `,
  styles: `
    /* The column is never wider than the card: an input or a fieldset would stretch it on a phone. */
    .new-code,
    .made {
      display: grid;
      grid-template-columns: minmax(0, 1fr);
      gap: 1rem;
    }

    .new-code {
      max-width: 36rem;
    }

    fieldset {
      min-width: 0;
      margin: 0;
      padding: 0;
      border: 0;
    }

    legend {
      margin-block-end: 0.5rem;
      font-weight: 500;
    }

    .mono {
      font-family: ui-monospace, 'Cascadia Mono', Consolas, monospace;
    }

    .device-good {
      color: var(--success);
    }

    .made {
      padding-block-start: 1.25rem;
      border-block-start: 1px solid var(--border);
    }

    .made > * {
      margin: 0;
    }

    .code-box,
    .message {
      padding: 0.75rem;
      border-radius: var(--radius-md);
      background: var(--surface-2);
      overflow-wrap: anywhere;
      user-select: all;
    }

    .message {
      margin-block: 0.5rem 0;
      white-space: pre-wrap;
    }

    summary {
      cursor: pointer;
    }
  `,
})
export class OfflineNewCodeComponent {
  private readonly api = inject(OfflineCopyApi);
  protected readonly clock = inject(Clock);

  readonly signingKey = input.required<CryptoKey>();
  /** A code was made and kept. */
  readonly added = output<OfflineCode>();

  protected readonly nameMax = customerNameMax;
  protected readonly noteMax = noteMax;
  protected readonly periods = periods;
  protected readonly messages = { before_today: 'اختر اليوم أو يومًا بعده.' };

  protected readonly form = inject(NonNullableFormBuilder).group({
    name: '',
    scope: 'device' as 'device' | 'any',
    device: '',
    period: 'm1' as Period,
    until: '',
    note: '',
  });

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly made = signal<OfflineCode | null>(null);
  protected readonly message = computed(() => {
    const m = this.made();
    return m ? customerMessage(termsOf(m), m.code) : '';
  });

  hasUnsavedChanges(): boolean {
    return this.form.dirty;
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  protected deviceText(id: string): string {
    return formatDeviceId(id);
  }

  /** The typed device number as it will be used, once it is whole and has no typo. */
  protected goodDevice(): string | null {
    const typed = this.form.controls.device.value;
    return isDeviceId(typed) ? formatDeviceId(normalizeDeviceId(typed)) : null;
  }

  protected periodSummary(): string {
    if (this.form.controls.period.value === 'none') {
      return 'الكود لا ينتهي.';
    }
    const day = this.lastDay();
    return day ? `آخر يوم يعمل فيه: ${formatLongDate(day)}.` : 'اختر آخر يوم يعمل فيه الكود.';
  }

  /** Counted from today on this device; null for a code with no end or no date chosen yet. */
  private lastDay(): string | null {
    const today = this.clock.today();
    switch (this.form.controls.period.value) {
      case 'd14':
        return addDays(today, 14);
      case 'm1':
        return addMonths(today, 1);
      case 'm3':
        return addMonths(today, 3);
      case 'm6':
        return addMonths(today, 6);
      case 'y1':
        return addMonths(today, 12);
      case 'date':
        return this.form.controls.until.value || null;
      case 'none':
        return null;
    }
  }

  protected async make(): Promise<void> {
    const value = this.form.getRawValue();
    const today = this.clock.today();
    const expires = this.lastDay();
    const local: FieldErrors = {};
    if (!value.name.trim()) {
      local['name'] = ['required'];
    }
    if (value.scope === 'device' && !isDeviceId(value.device)) {
      local['device'] = [value.device.trim() ? 'invalid_device' : 'required'];
    }
    if (value.period === 'date' && (!expires || expires < today)) {
      local['until'] = [expires ? 'before_today' : 'required'];
    }
    this.error.set(null);
    this.errors.set(local);
    if (Object.keys(local).length > 0) {
      return;
    }

    this.busy.set(true);
    this.made.set(null);
    try {
      const code = await issueCode(this.signingKey(), {
        name: value.name.trim(),
        issued: today,
        expires,
        device: value.scope === 'device' ? normalizeDeviceId(value.device) : null,
      });
      const kept = await firstValueFrom(this.api.addCode(code, value.note.trim() || null));
      this.form.reset();
      this.made.set(kept);
      this.added.emit(kept);
    } catch (error) {
      const failure = readApiFailure(error);
      if (failure.fields['note']) {
        this.errors.set(failure.fields);
      } else {
        this.error.set(failureText(error));
      }
    } finally {
      this.busy.set(false);
    }
  }
}

function termsOf(code: OfflineCode): OfflineTerms {
  return {
    name: code.name,
    issued: code.issuedOn,
    expires: code.expiresOn,
    device: code.device,
  };
}
