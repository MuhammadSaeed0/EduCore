import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  forwardRef,
  inject,
  input,
  model,
  signal,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { formatDate } from './format';

let nextId = 0;

/** How long typing must pause before a typed date is taken, in ms. */
const typingPause = 800;

/**
 * A native date field with the chosen date written beside it as dd/mm/yyyy.
 * The browser draws <input type=date> in its own language and order (an
 * English browser shows 12/20/2026), so the Arabic reading sits next to it
 * and is tied to the field for screen readers. The value stays ISO
 * ("2026-12-20"), as the API expects. Works with formControlName or with
 * [(value)].
 */
@Component({
  selector: 'app-date-input',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'date-input' },
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => DateInput), multi: true },
  ],
  template: `
    <input
      type="date"
      dir="ltr"
      [id]="inputId()"
      [value]="value()"
      [max]="max() ?? ''"
      [min]="min() ?? ''"
      [disabled]="disabled()"
      [attr.aria-describedby]="text() ? textId : null"
      (keydown)="keyDown($event)"
      (input)="edited($event)"
      (change)="edited($event)"
      (blur)="left($event)"
    />
    @if (text(); as shown) {
      <span class="date-text" [id]="textId">{{ shown }}</span>
    }
  `,
})
export class DateInput implements ControlValueAccessor {
  /** The chosen date, "yyyy-MM-dd", or empty. */
  readonly value = model<string>('');
  readonly max = input<string | null>(null);
  readonly min = input<string | null>(null);
  /** The id of the inner input, for a <label for>. */
  readonly inputId = input<string | null>(null);

  protected readonly disabled = signal(false);
  protected readonly textId = `date-text-${++nextId}`;
  protected readonly text = computed(() => formatDate(this.value() || null));

  private onChange: (value: string) => void = () => {};
  private touched: () => void = () => {};

  /** True from a key press until the typed date is taken. */
  private typing = false;
  private pending: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.pending));
  }

  protected keyDown(event: KeyboardEvent): void {
    if (event.key === 'Enter') {
      this.take(event.target as HTMLInputElement, true);
    } else if (event.key !== 'Tab') {
      this.typing = true;
    }
  }

  /**
   * The browser reports every complete step while a date is typed (month, then day, then
   * each digit of the year), so a typed date is taken once typing pauses, on Enter, or when
   * the field is left; a date chosen in the calendar is taken at once.
   */
  protected edited(event: Event): void {
    const field = event.target as HTMLInputElement;
    clearTimeout(this.pending);
    if (this.typing) {
      this.pending = setTimeout(() => this.take(field, false), typingPause);
    } else {
      this.take(field, true);
    }
  }

  protected left(event: Event): void {
    if (this.typing) {
      this.take(event.target as HTMLInputElement, true);
    }
    this.touched();
  }

  /**
   * Takes the field's date. One outside min..max, or not a whole date, goes back to the last
   * good value instead of reaching the screen; a year still being typed (0002, 0020, 0202)
   * is waited for, unless typing is over.
   */
  private take(field: HTMLInputElement, final: boolean): void {
    clearTimeout(this.pending);
    const value = field.value;
    if (/^0\d{3}-/.test(value) && !final) {
      return;
    }
    this.typing = false;
    const outside =
      /^0\d{3}-/.test(value) ||
      (value !== '' && !/^\d{4}-\d{2}-\d{2}$/.test(value)) ||
      (value !== '' && !!this.max() && value > this.max()!) ||
      (value !== '' && !!this.min() && value < this.min()!);
    if (outside) {
      field.value = this.value();
      return;
    }
    if (value !== this.value()) {
      this.value.set(value);
      this.onChange(value);
    }
  }

  writeValue(value: string | null): void {
    this.value.set(value ?? '');
  }

  registerOnChange(fn: (value: string) => void): void {
    this.onChange = fn;
  }

  registerOnTouched(fn: () => void): void {
    this.touched = fn;
  }

  setDisabledState(disabled: boolean): void {
    this.disabled.set(disabled);
  }
}
