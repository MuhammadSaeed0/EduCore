import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  OnInit,
  computed,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { CentreService } from '../../core/centre.service';
import { ReminderTemplate, RemindersApi } from '../../core/api/reminders.api';
import { FieldErrors, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';

/** The longest wording the server keeps. */
export const reminderTemplateMaxLength = 1000;

/** What each placeholder stands for, for the insert buttons and the preview. */
const placeholderLabels: Record<string, string> = {
  '{اسم_الطالب}': 'اسم الطالب',
  '{ولي_الأمر}': 'اسم ولي الأمر',
  '{المبلغ}': 'المبلغ المستحق',
  '{الشهور}': 'الشهور',
  '{اسم_السنتر}': 'اسم السنتر',
  '{تليفون_السنتر}': 'تليفون السنتر',
};

/**
 * Fills the placeholders like the server does, so the preview reads like the real message:
 * a line left ending in a separator (an empty value) is tidied.
 */
export function renderReminder(template: string, values: Record<string, string>): string {
  let text = template;
  for (const [placeholder, value] of Object.entries(values)) {
    text = text.split(placeholder).join(value);
  }
  return text
    .split('\n')
    .map((line) =>
      line
        .trim()
        .replace(/[-—،,:]+$/u, '')
        .trimEnd(),
    )
    .join('\n')
    .trim();
}

/** The manager's wording of the WhatsApp payment reminder, with a live preview. */
@Component({
  selector: 'app-reminder-template-editor',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [FieldErrorsComponent],
  template: `
    <section class="card" aria-labelledby="reminder-title">
      <h2 id="reminder-title">رسالة التذكير بالدفع على واتساب</h2>
      <p class="muted">
        تظهر هذه الرسالة عند الضغط على زرار واتساب في صفحة المتأخرات وصفحة الطالب. واتساب يفتح
        والرسالة مكتوبة، والموظف هو اللي يضغط إرسال.
      </p>

      @if (loaded()) {
        <form (submit)="$event.preventDefault(); save()" novalidate>
          <div class="field">
            <label for="reminder-template">نص الرسالة</label>
            <textarea
              #box
              id="reminder-template"
              rows="7"
              [attr.maxlength]="maxLength"
              [value]="draft()"
              (input)="draft.set($any($event.target).value)"
            ></textarea>
            <p class="muted">{{ draft().length }} من {{ maxLength }} حرف</p>
            <app-field-errors [errors]="errors()" field="template" />
          </div>

          <div class="placeholders" role="group" aria-label="إضافة بيانات للرسالة">
            <span class="muted">إضافة:</span>
            @for (p of placeholders(); track p) {
              <button type="button" class="secondary" (click)="insert(p)">
                {{ label(p) }}
              </button>
            }
          </div>

          <h3>شكل الرسالة</h3>
          <p class="reminder-preview" dir="auto">{{ preview() }}</p>

          @if (needsReview()) {
            <p class="muted">
              راجع الرسالة، ولو مناسبة كما هي اضغط حفظ لاعتمادها، علشان تتشال من خطوات البداية.
            </p>
          }
          <div class="actions">
            <button type="submit" [disabled]="busy() || !(dirty() || needsReview())">
              حفظ الرسالة
            </button>
            @if (!isDefault() || draft() !== defaultTemplate()) {
              <button type="button" class="secondary" [disabled]="busy()" (click)="useDefault()">
                الرجوع للرسالة الأصلية
              </button>
            }
          </div>
        </form>
      }

      @if (status(); as message) {
        <p class="status" role="status">{{ message }}</p>
      }
      @if (general(); as message) {
        <p class="status error" role="alert">{{ message }}</p>
      }
    </section>
  `,
})
export class ReminderTemplateEditorComponent implements OnInit {
  private readonly api = inject(RemindersApi);
  private readonly centres = inject(CentreService);
  private readonly box = viewChild<ElementRef<HTMLTextAreaElement>>('box');

  protected readonly maxLength = reminderTemplateMaxLength;
  protected readonly saved = signal<ReminderTemplate | null>(null);
  protected readonly draft = signal('');
  protected readonly busy = signal(false);
  protected readonly errors = signal<FieldErrors>({});
  protected readonly general = signal<string | null>(null);
  protected readonly status = signal<string | null>(null);

  protected readonly loaded = computed(() => this.saved() !== null);
  protected readonly isDefault = computed(() => this.saved()?.isDefault ?? true);
  protected readonly defaultTemplate = computed(() => this.saved()?.defaultTemplate ?? '');
  protected readonly placeholders = computed(() => this.saved()?.placeholders ?? []);
  /** Never saved yet: saving it unchanged is how a manager approves the default wording. */
  protected readonly needsReview = computed(() => this.saved() !== null && !this.saved()!.reviewed);
  protected readonly dirty = computed(
    () => this.saved() !== null && this.draft().trim() !== this.saved()!.template,
  );

  /** The message as a guardian would read it, with example values. */
  protected readonly preview = computed(() => {
    const centre = this.centres.centre();
    return renderReminder(this.draft(), {
      '{اسم_الطالب}': 'أحمد محمود',
      '{ولي_الأمر}': 'محمود السيد',
      '{المبلغ}': '600 ج.م',
      '{الشهور}': 'نوفمبر وديسمبر 2026',
      '{اسم_السنتر}': centre?.name ?? '',
      '{تليفون_السنتر}': centre?.phone ?? '',
    });
  });

  ngOnInit(): void {
    this.api.template().subscribe({
      next: (t) => this.take(t),
      error: (error: unknown) => this.general.set(readApiFailure(error).general),
    });
  }

  hasUnsavedChanges(): boolean {
    return this.dirty();
  }

  protected label(placeholder: string): string {
    return placeholderLabels[placeholder] ?? placeholder;
  }

  /** Puts the placeholder where the cursor is, and keeps the cursor after it. */
  protected insert(placeholder: string): void {
    const box = this.box()?.nativeElement;
    const text = this.draft();
    const start = box?.selectionStart ?? text.length;
    const end = box?.selectionEnd ?? text.length;
    this.draft.set(text.slice(0, start) + placeholder + text.slice(end));
    if (box) {
      box.value = this.draft();
      box.focus();
      box.setSelectionRange(start + placeholder.length, start + placeholder.length);
    }
  }

  protected save(): void {
    this.send(this.draft(), 'تم حفظ رسالة التذكير.');
  }

  protected useDefault(): void {
    this.send('', 'رجعت رسالة التذكير للنص الأصلي.');
  }

  private send(template: string, done: string): void {
    this.busy.set(true);
    this.errors.set({});
    this.general.set(null);
    this.status.set(null);
    this.api.setTemplate(template).subscribe({
      next: (t) => {
        this.busy.set(false);
        this.take(t);
        this.status.set(done);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.errors.set(failure.fields);
        this.general.set(failure.general);
      },
    });
  }

  private take(t: ReminderTemplate): void {
    this.saved.set(t);
    this.draft.set(t.template);
  }
}
