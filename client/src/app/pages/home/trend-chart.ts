import {
  Component,
  ElementRef,
  OnInit,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { TrendApi, TrendMonth } from '../../core/api/trend.api';
import { formatMoney, formatMonth, monthNames } from '../../shared/format';

interface Bar {
  series: 'in' | 'out';
  /** Percent of the plot's height. */
  bottom: number;
  height: number;
  below: boolean;
}

const wholeNumber = new Intl.NumberFormat('en-US', { maximumFractionDigits: 0 });

/** Whole pounds, for the labels around the bars; exact amounts are in the details and the table. */
const pounds = (piasters: number): string => wholeNumber.format(Math.round(piasters / 100) || 0);

/** What went out of the month: the expenses and the teachers' pay the centre records. */
const spent = (m: TrendMonth): number => (m.expensesPiasters ?? 0) + (m.payoutsPiasters ?? 0);

/** A round step (1, 2 or 5 times a power of ten, in whole pounds) that cuts the range in about five. */
function roundStep(range: number): number {
  const rough = Math.max(range / 5, 100);
  const power = 10 ** Math.floor(Math.log10(rough));
  return ([1, 2, 5, 10].find((n) => n * power >= rough * 0.999) ?? 10) * power;
}

/**
 * The home page's last six months, for managers: what was collected beside what was spent, with
 * each month's net and attendance rate under it. What the centre does not have (a feature that is
 * off) comes without numbers and is left out. The same numbers are in a table for screen readers.
 */
@Component({
  selector: 'app-trend-chart',
  template: `
    @if (months(); as list) {
      <section class="card trend" aria-labelledby="trend-title">
        <div>
          <h2 id="trend-title">آخر 6 شهور</h2>
          @if (hasMoney()) {
            <p class="muted">
              {{
                hasSpent()
                  ? 'المبالغ بالجنيه، والمحصل بعد خصم المردود للطلاب.'
                  : 'المحصل كل شهر بالجنيه، بعد خصم المردود للطلاب.'
              }}
            </p>
          } @else {
            <p class="muted">نسبة الحضور كل شهر.</p>
          }
        </div>

        @if (empty()) {
          <p class="muted">لسه مفيش حركة مسجلة في آخر 6 شهور.</p>
        } @else {
          @if (hasMoney() && hasSpent()) {
            <ul class="trend-legend">
              <li><span class="trend-key in" aria-hidden="true"></span>المحصل</li>
              <li><span class="trend-key out" aria-hidden="true"></span>{{ spentName() }}</li>
            </ul>
          }

          <div #scroller class="trend-scroll">
            <div class="trend-chart">
              @if (hasMoney()) {
                <div class="trend-axis" aria-hidden="true" [style.min-width.ch]="axisWidth()">
                  @for (tick of scale().ticks; track tick.value) {
                    <span class="trend-tick" dir="ltr" [style.bottom.%]="tick.at">
                      {{ tick.label }}
                    </span>
                  }
                </div>
                <div class="trend-lines" aria-hidden="true">
                  @for (tick of scale().ticks; track tick.value) {
                    <span [class.zero]="tick.value === 0" [style.bottom.%]="tick.at"></span>
                  }
                </div>
              }
              @if (hasSpent()) {
                <span class="trend-row-name net" aria-hidden="true">الصافي</span>
              }
              @if (hasAttendance()) {
                <span class="trend-row-name rate" aria-hidden="true">الحضور</span>
              }

              @for (m of list; track m.month; let i = $index) {
                <div
                  class="trend-month"
                  role="img"
                  tabindex="0"
                  [style.grid-column]="i + 2"
                  [class.active]="active() === m"
                  [attr.aria-label]="summary(m)"
                  (pointerenter)="point(m)"
                  (focus)="point(m)"
                >
                  @if (hasMoney()) {
                    <div class="trend-plot">
                      @for (bar of bars(m); track bar.series) {
                        <span class="trend-slot">
                          <span
                            class="trend-bar"
                            [class.in]="bar.series === 'in'"
                            [class.out]="bar.series === 'out'"
                            [class.below]="bar.below"
                            [style.bottom.%]="bar.bottom"
                            [style.height.%]="bar.height"
                          ></span>
                        </span>
                      }
                    </div>
                  }
                  <span class="trend-name">{{ shortName(m) }}</span>
                  @if (hasSpent()) {
                    <span class="trend-net" dir="ltr">{{ net(m) }}</span>
                  }
                  @if (hasAttendance()) {
                    <span class="trend-rate" dir="ltr">{{ rate(m) }}</span>
                  }
                </div>
              }
            </div>
          </div>

          @if (active(); as m) {
            <dl class="trend-details" aria-hidden="true">
              <div class="trend-details-month">
                <dt class="visually-hidden">الشهر</dt>
                <dd>{{ fullName(m) }}</dd>
              </div>
              @for (item of figures(m); track item.name) {
                <div>
                  <dt>{{ item.name }}</dt>
                  <dd>{{ item.value }}</dd>
                </div>
              }
            </dl>
          }

          <div class="visually-hidden">
            <table>
              <caption>
                أرقام آخر 6 شهور
              </caption>
              <thead>
                <tr>
                  <th scope="col">الشهر</th>
                  @for (item of figures(list[0]); track item.name) {
                    <th scope="col">{{ item.name }}</th>
                  }
                </tr>
              </thead>
              <tbody>
                @for (m of list; track m.month) {
                  <tr>
                    <th scope="row">{{ fullName(m) }}</th>
                    @for (item of figures(m); track item.name) {
                      <td>{{ item.value }}</td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
        }
      </section>
    }
  `,
})
export class TrendChartComponent implements OnInit {
  private readonly api = inject(TrendApi);

  protected readonly months = signal<TrendMonth[] | null>(null);
  private readonly scroller = viewChild<ElementRef<HTMLElement>>('scroller');
  private readonly pointed = signal<TrendMonth | null>(null);

  /** The month in the details line: the one last pointed at, or the current month. */
  protected readonly active = computed(() => this.pointed() ?? this.months()?.at(-1) ?? null);

  private readonly first = computed(() => this.months()?.[0]);
  protected readonly hasMoney = computed(() => (this.first()?.collectedPiasters ?? null) !== null);
  private readonly hasExpenses = computed(() => (this.first()?.expensesPiasters ?? null) !== null);
  private readonly hasPayouts = computed(() => (this.first()?.payoutsPiasters ?? null) !== null);
  protected readonly hasSpent = computed(() => this.hasExpenses() || this.hasPayouts());
  protected readonly hasAttendance = computed(() => (this.first()?.recorded ?? null) !== null);
  protected readonly empty = computed(() =>
    (this.months() ?? []).every((m) => !m.collectedPiasters && !spent(m) && !m.recorded),
  );

  protected readonly spentName = computed(() =>
    this.hasExpenses() && this.hasPayouts()
      ? 'المصروفات ومرتبات المدرسين'
      : this.hasPayouts()
        ? 'مرتبات المدرسين'
        : 'المصروفات',
  );

  /** One scale for both bars of every month, always holding zero; round ticks, highest first. */
  protected readonly scale = computed(() => {
    const values = (this.months() ?? []).flatMap((m) => [m.collectedPiasters ?? 0, spent(m)]);
    const high = Math.max(0, ...values);
    const low = Math.min(0, ...values);
    const step = roundStep(high - low);
    const bottom = Math.floor(low / step) * step;
    const top = Math.max(Math.ceil(high / step) * step, bottom + step);
    const count = Math.round((top - bottom) / step);
    const ticks = Array.from({ length: count + 1 }, (_, i) => {
      const value = top - i * step || 0;
      return { value, label: pounds(value), at: ((value - bottom) / (top - bottom)) * 100 };
    });
    return { bottom, range: top - bottom, ticks };
  });

  protected readonly axisWidth = computed(() =>
    Math.max(...this.scale().ticks.map((t) => t.label.length)),
  );

  constructor() {
    // Where the six months do not fit, start at the current one (the far end, right to left).
    effect(() => {
      const element = this.scroller()?.nativeElement;
      if (element) {
        element.scrollLeft = -element.scrollWidth;
      }
    });
  }

  ngOnInit(): void {
    // The home page works without the chart, so a failure just leaves it out.
    this.api.get().subscribe({
      next: (report) => this.months.set(report.months),
      error: () => undefined,
    });
  }

  protected point(month: TrendMonth): void {
    this.pointed.set(month);
  }

  protected bars(m: TrendMonth): Bar[] {
    const { bottom, range } = this.scale();
    return [
      { series: 'in' as const, value: m.collectedPiasters ?? 0 },
      { series: 'out' as const, value: spent(m) },
    ]
      .filter((s) => s.value !== 0)
      .map(({ series, value }) => ({
        series,
        bottom: ((Math.min(value, 0) - bottom) / range) * 100,
        height: (Math.abs(value) / range) * 100,
        below: value < 0,
      }));
  }

  /** Every figure the centre has, by name: the table's columns and the details line. */
  protected figures(m: TrendMonth): { name: string; value: string }[] {
    const money = (name: string, value: number | null) =>
      value === null ? [] : [{ name, value: formatMoney(value) }];
    return [
      ...money('المحصل', m.collectedPiasters),
      ...money('المصروفات', m.expensesPiasters),
      ...money('مرتبات المدرسين', m.payoutsPiasters),
      ...(this.hasSpent() ? money('الصافي', m.netPiasters) : []),
      ...(this.hasAttendance() ? [{ name: 'نسبة الحضور', value: this.rate(m) }] : []),
    ];
  }

  protected summary(m: TrendMonth): string {
    const figures = this.figures(m).map((f) => `${f.name} ${f.value}`);
    return `${this.fullName(m)}: ${figures.join('، ')}`;
  }

  protected net(m: TrendMonth): string {
    return pounds(m.netPiasters ?? 0);
  }

  /** Present out of all recorded; a dash when no attendance was recorded. */
  protected rate(m: TrendMonth): string {
    return m.recorded ? `${Math.round(((m.present ?? 0) * 100) / m.recorded)}%` : '—';
  }

  protected shortName(m: TrendMonth): string {
    return monthNames[Number(m.month.slice(5, 7)) - 1];
  }

  protected fullName(m: TrendMonth): string {
    return formatMonth(m.month.slice(0, 7));
  }
}
