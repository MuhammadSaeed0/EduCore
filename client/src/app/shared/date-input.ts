import {
  ChangeDetectionStrategy,
  Component,
  computed,
  forwardRef,
  input,
  model,
  signal,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { formatDate } from './format';

let nextId = 0;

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
      (input)="pick($event)"
      (change)="pick($event)"
      (blur)="touched()"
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
  protected touched: () => void = () => {};

  /**
   * A date outside min..max (typed by hand, since the picker already keeps
   * to them) or a half-typed one goes back to the last good value instead of
   * reaching the screen.
   */
  protected pick(event: Event): void {
    const field = event.target as HTMLInputElement;
    const value = field.value;
    const outside =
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
