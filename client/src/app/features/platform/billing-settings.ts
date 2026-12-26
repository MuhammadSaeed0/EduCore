import { Component, ElementRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { BillingSettings } from '../../core/api/models';
import { PlatformApi } from '../../core/api/platform.api';
import { platformTitle } from '../../core/site';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { reminderTemplateMaxLength, renderReminder } from '../settings/reminder-template-editor';

/** The longest issuer name the server keeps. */
export const issuerNameMaxLength = 150;

/** Each placeholder's name on its insert button, and an example of it for the preview. */
const placeholders: Record<string, { label: string; example: string }> = {
  '{اسم_المدير}': { label: 'اسم المدير', example: 'أحمد محمود' },
  '{اسم_السنتر}': { label: 'اسم السنتر', example: 'اسم السنتر' },
  '{تاريخ_الانتهاء}': { label: 'تاريخ الانتهاء', example: '31/01/2027' },
  '{سعر_التجديد}': { label: 'سعر التجديد', example: '500 ج.م' },
  '{بداية_التجديد}': { label: 'بداية التجديد', example: '01/02/2027' },
  '{نهاية_التجديد}': { label: 'نهاية التجديد', example: '28/02/2027' },
  '{المستحق}': { label: 'المستحق', example: '0 ج.م' },
  '{اسم_الجهة}': { label: 'اسم الجهة', example: '' },
};

/**
 * What centres read from the platform about their subscription: the name on their receipts, and the
 * wording of the WhatsApp renewal reminder with a live preview. Saved together.
 */
@Component({
  selector: 'app-billing-settings',
  imports: [FieldErrorsComponent],
  template: `
    <section class="card" aria-labelledby="billing-settings-title">
      <h2 id="billing-settings-title">إيصالات السناتر ورسالة التجديد</h2>

      @if (saved(); as s) {
        <form (submit)="$event.preventDefault(); save()" novalidate>
          <div class="field">
            <label for="issuer-name">اسم الجهة على الإيصالات</label>
            <input
              id="issuer-name"
              [attr.maxlength]="issuerMaxLength"
              [value]="issuer()"
              (input)="edit(issuer, $any($event.target).value)"
            />
            <p class="muted">
              اسمك أو اسم شركتك كما يظهر للسناتر. لو تركته فارغًا يظهر "{{ fallbackIssuer }}".
            </p>
            <app-field-errors [errors]="errors()" field="issuerName" />
          </div>

          <div class="field">
            <label for="reminder-template">رسالة تجديد الاشتراك على واتساب</label>
            <textarea
              #box
              id="reminder-template"
              rows="7"
              [attr.maxlength]="maxLength"
              [value]="draft()"
              (input)="edit(draft, $any($event.target).value)"
            ></textarea>
            <p class="muted">{{ draft().length }} من {{ maxLength }} حرف</p>
            <app-field-errors [errors]="errors()" field="template" />
          </div>

          <div class="placeholders" role="group" aria-label="إضافة بيانات للرسالة">
            <span class="muted">إضافة:</span>
            @for (p of s.placeholders; track p) {
              <button type="button" class="secondary" (click)="insert(p)">{{ label(p) }}</button>
            }
          </div>

          <h3>شكل الرسالة</h3>
          <p class="reminder-preview" dir="auto">{{ preview() }}</p>

          <div class="actions">
            <button type="submit" [disabled]="busy() || !dirty()">حفظ</button>
            @if (draft() !== s.defaultTemplate) {
              <button
                type="button"
                class="secondary"
                [disabled]="busy()"
                (click)="edit(draft, s.defaultTemplate)"
              >
                الرجوع للرسالة الأصلية
              </button>
            }
          </div>
        </form>
      }

      @if (done()) {
        <p class="status" role="status">تم الحفظ.</p>
      }
      @if (general(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
    </section>
  `,
})
export class BillingSettingsComponent implements OnInit {
  private readonly api = inject(PlatformApi);
  private readonly box = viewChild<ElementRef<HTMLTextAreaElement>>('box');

  protected readonly maxLength = reminderTemplateMaxLength;
  protected readonly issuerMaxLength = issuerNameMaxLength;
  protected readonly fallbackIssuer = platformTitle;
  protected readonly saved = signal<BillingSettings | null>(null);
  protected readonly issuer = signal('');
  protected readonly draft = signal('');
  protected readonly busy = signal(false);
  protected readonly done = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);

  protected readonly dirty = computed(() => {
    const s = this.saved();
    return (
      s !== null &&
      (this.issuer().trim() !== (s.issuerName ?? '') || this.draft().trim() !== s.template)
    );
  });

  /** The message as a centre's manager would read it, with example values. */
  protected readonly preview = computed(() => {
    const values = Object.fromEntries(
      Object.entries(placeholders).map(([key, p]) => [key, p.example]),
    );
    return renderReminder(this.draft(), { ...values, '{اسم_الجهة}': this.issuer().trim() });
  });

  ngOnInit(): void {
    this.api.billingSettings().subscribe({
      next: (s) => this.take(s),
      error: (error: unknown) => this.general.set(readApiFailure(error).general),
    });
  }

  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  protected label(placeholder: string): string {
    return placeholders[placeholder]?.label ?? placeholder;
  }

  protected edit(field: typeof this.draft, value: string): void {
    field.set(value);
    this.done.set(false);
  }

  /** Puts the placeholder where the cursor is, and keeps the cursor after it. */
  protected insert(placeholder: string): void {
    const box = this.box()!.nativeElement;
    const [start, end] = [box.selectionStart, box.selectionEnd];
    const text = this.draft();
    this.edit(this.draft, text.slice(0, start) + placeholder + text.slice(end));
    box.value = this.draft();
    box.focus();
    box.setSelectionRange(start + placeholder.length, start + placeholder.length);
  }

  protected save(): void {
    this.busy.set(true);
    this.done.set(false);
    this.errors.set({});
    this.general.set(null);
    const input = { issuerName: this.issuer().trim() || null, template: this.draft().trim() };
    this.api.setBillingSettings(input).subscribe({
      next: (s) => {
        this.busy.set(false);
        this.take(s);
        this.done.set(true);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.errors.set(failure.fields);
        this.general.set(failure.general);
      },
    });
  }

  private take(s: BillingSettings): void {
    this.saved.set(s);
    this.issuer.set(s.issuerName ?? '');
    this.draft.set(s.template);
  }
}
