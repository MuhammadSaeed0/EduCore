import { ChangeDetectionStrategy, Component, computed, input, output } from '@angular/core';
import { monthNames } from './format';

/**
 * A month chooser in Arabic: a month name and a year, side by side. It holds
 * and emits the ISO month ("2026-12") that the API takes, so swapping it for
 * a native <input type=month> changes nothing the server sees; only the words
 * on screen, which the browser would otherwise show in its own language.
 */
@Component({
  selector: 'app-month-picker',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'month-picker', role: 'group', '[attr.aria-label]': 'label()' },
  template: `
    <select #monthSelect aria-label="الشهر" (change)="pick(yearSelect.value, monthSelect.value)">
      @for (name of names; track $index) {
        <option
          [value]="$index + 1"
          [selected]="$index + 1 === month()"
          [disabled]="!allowed(year(), $index + 1)"
        >
          {{ name }}
        </option>
      }
    </select>
    <select #yearSelect aria-label="السنة" (change)="pick(yearSelect.value, monthSelect.value)">
      @for (y of years(); track y) {
        <option [value]="y" [selected]="y === year()">{{ y }}</option>
      }
    </select>
  `,
})
export class MonthPicker {
  /** The chosen month, "yyyy-MM". */
  readonly value = input.required<string>();
  /** The latest month that may be chosen, "yyyy-MM". */
  readonly max = input<string | null>(null);
  /** The earliest month that may be chosen; five years before max by default. */
  readonly min = input<string | null>(null);
  /** The name of the whole group, read by screen readers. */
  readonly label = input('الشهر');

  readonly valueChange = output<string>();

  protected readonly names = monthNames;

  /** The value shown: the latest allowed month until a valid one arrives. */
  private readonly shown = computed(() =>
    /^\d{4}-\d{2}$/.test(this.value()) ? this.value() : this.last(),
  );
  protected readonly year = computed(() => Number(this.shown().slice(0, 4)));
  protected readonly month = computed(() => Number(this.shown().slice(5, 7)));

  private readonly last = computed(() => this.max() ?? `${new Date().getFullYear() + 1}-12`);
  private readonly first = computed(
    () => this.min() ?? `${Number(this.last().slice(0, 4)) - 5}-01`,
  );

  protected readonly years = computed(() => {
    const from = Math.min(Number(this.first().slice(0, 4)), this.year());
    const to = Math.max(Number(this.last().slice(0, 4)), this.year());
    const list: number[] = [];
    for (let y = to; y >= from; y--) {
      list.push(y);
    }
    return list;
  });

  protected allowed(year: number, month: number): boolean {
    const value = iso(year, month);
    return value >= this.first() && value <= this.last();
  }

  /**
   * Reads both selects as they stand, so a quick second pick never pairs
   * with a stale first one. A month outside the range moves to its nearest end.
   */
  protected pick(year: string, month: string): void {
    let value = iso(Number(year), Number(month));
    if (value > this.last()) {
      value = this.last();
    } else if (value < this.first()) {
      value = this.first();
    }
    if (value !== this.shown()) {
      this.valueChange.emit(value);
    }
  }
}

function iso(year: number, month: number): string {
  return `${year}-${String(month).padStart(2, '0')}`;
}
