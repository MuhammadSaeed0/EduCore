import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  computed,
  forwardRef,
  inject,
  input,
  model,
  signal,
  viewChild,
} from '@angular/core';
import { ControlValueAccessor, NG_VALUE_ACCESSOR } from '@angular/forms';
import { formatDate, toWesternDigits } from './format';
import { IconComponent } from './icon';

let nextId = 0;

/** How long typing must pause before a typed date is taken, in ms. */
const typingPause = 800;

const separator = '[-/. ]+';
const dayFirst = new RegExp(`^(\\d{1,2})${separator}(\\d{1,2})${separator}(\\d{4})$`);
const yearFirst = new RegExp(`^(\\d{4})${separator}(\\d{1,2})${separator}(\\d{1,2})$`);

/**
 * A typed date → "yyyy-MM-dd": day first (20/12/2026, 5-1-2026, 20.12.2026, Arabic digits
 * too) or year first as pasted from elsewhere (2026-12-20). '' for an empty text; null when
 * it is not a real date with a four-digit year.
 */
export function parseTypedDate(text: string): string | null {
  const plain = toWesternDigits(text).trim();
  if (plain === '') {
    return '';
  }
  const day = dayFirst.exec(plain);
  const year = day ? null : yearFirst.exec(plain);
  const [y, m, d] = day
    ? [Number(day[3]), Number(day[2]), Number(day[1])]
    : year
      ? [Number(year[1]), Number(year[2]), Number(year[3])]
      : [0, 0, 0];
  if (y < 1000 || m < 1 || m > 12 || d < 1 || d > new Date(Date.UTC(y, m, 0)).getUTCDate()) {
    return null;
  }
  return `${y}-${String(m).padStart(2, '0')}-${String(d).padStart(2, '0')}`;
}

/** The text holds a whole date (its year typed last, or year first in full), so typing is done. */
function complete(text: string): boolean {
  const plain = toWesternDigits(text).trim();
  return dayFirst.test(plain) || /^\d{4}-\d{2}-\d{2}$/.test(plain);
}

/**
 * A date field that reads dd/mm/yyyy in every browser language: a text field for typing, and
 * a calendar button that opens the browser's own picker (a hidden native date field). The
 * value stays ISO ("2026-12-20"), as the API expects. Works with formControlName or with
 * [(value)].
 */
@Component({
  selector: 'app-date-input',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [IconComponent],
  host: { class: 'date-input' },
  providers: [
    { provide: NG_VALUE_ACCESSOR, useExisting: forwardRef(() => DateInput), multi: true },
  ],
  template: `
    <input
      #field
      type="text"
      dir="ltr"
      inputmode="numeric"
      autocomplete="off"
      placeholder="dd/mm/yyyy"
      maxlength="10"
      [id]="inputId()"
      [value]="shown()"
      [disabled]="disabled()"
      [attr.aria-describedby]="hintId"
      (keydown)="keyDown($event)"
      (input)="edited()"
      (blur)="left()"
    />
    <span class="visually-hidden" [id]="hintId">يوم/شهر/سنة</span>
    <button
      type="button"
      class="date-calendar"
      aria-label="اختيار من التقويم"
      [disabled]="disabled()"
      (click)="openCalendar()"
    >
      <app-icon name="calendar" />
    </button>
    <input
      #native
      type="date"
      class="date-native"
      tabindex="-1"
      aria-hidden="true"
      [value]="value()"
      [max]="max() ?? ''"
      [min]="min() ?? ''"
      (change)="picked()"
    />
  `,
})
export class DateInput implements ControlValueAccessor {
  /** The chosen date, "yyyy-MM-dd", or empty. */
  readonly value = model<string>('');
  readonly max = input<string | null>(null);
  readonly min = input<string | null>(null);
  /** The id of the inner text field, for a <label for>. */
  readonly inputId = input<string | null>(null);

  protected readonly disabled = signal(false);
  protected readonly hintId = `date-hint-${++nextId}`;
  protected readonly shown = computed(() => formatDate(this.value() || null));

  private readonly field = viewChild.required<ElementRef<HTMLInputElement>>('field');
  private readonly native = viewChild.required<ElementRef<HTMLInputElement>>('native');

  private onChange: (value: string) => void = () => {};
  private touched: () => void = () => {};
  private pending: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    inject(DestroyRef).onDestroy(() => clearTimeout(this.pending));
  }

  protected keyDown(event: KeyboardEvent): void {
    if (event.key === 'Enter') {
      this.take(true);
    } else if (event.key === 'ArrowDown' && event.altKey) {
      event.preventDefault();
      this.openCalendar();
    }
  }

  /**
   * A whole date (the year typed last) is taken at once; anything else once typing pauses,
   * on Enter, or when the field is left.
   */
  protected edited(): void {
    clearTimeout(this.pending);
    if (complete(this.field().nativeElement.value) && this.take(false)) {
      return;
    }
    this.pending = setTimeout(() => this.take(false), typingPause);
  }

  protected left(): void {
    this.take(true);
    this.touched();
  }

  protected openCalendar(): void {
    const native = this.native().nativeElement;
    try {
      native.showPicker();
    } catch {
      native.focus();
      native.click();
    }
  }

  /** A day chosen in the calendar is taken at once, and typing goes on in the text field. */
  protected picked(): void {
    const value = this.native().nativeElement.value;
    if (value && this.allowed(value)) {
      this.set(value);
    }
    const field = this.field().nativeElement;
    field.value = this.shown();
    field.focus();
  }

  /**
   * Takes the typed date when it is a real date within min..max (or the field is empty).
   * Before typing is over nothing else happens; after it, anything else goes back to the
   * last good value, and a good one is written out as dd/mm/yyyy.
   */
  private take(final: boolean): boolean {
    clearTimeout(this.pending);
    const field = this.field().nativeElement;
    const value = parseTypedDate(field.value);
    const good = value !== null && (value === '' || this.allowed(value));
    if (good) {
      this.set(value);
    }
    if (final) {
      field.value = this.shown();
    }
    return good;
  }

  private allowed(value: string): boolean {
    return !(this.max() && value > this.max()!) && !(this.min() && value < this.min()!);
  }

  private set(value: string): void {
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
