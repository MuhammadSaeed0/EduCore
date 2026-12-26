import { CardLabelsDirective } from '../../shared/card-labels';
import { MonthPicker } from '../../shared/month-picker';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ExpensesApi, ProfitReport, expenseCategoryNames } from '../../core/api/expenses.api';
import { Clock } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { formatMoney, formatMonth } from '../../shared/format';
import { ReportTabsComponent } from './report-tabs';

/** One month's money in and out by date: cash received minus expenses. */
@Component({
  selector: 'app-profit-report-page',
  imports: [CardLabelsDirective, MonthPicker, RouterLink, ReportTabsComponent],
  template: `
    <h1>صافي الربح الشهري</h1>
    <app-report-tabs />

    <div class="toolbar">
      <label>
        الشهر
        <app-month-picker [value]="month()" [max]="maxMonth" (valueChange)="setMonth($event)" />
      </label>
      <a routerLink="/expenses">المصروفات</a>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (report(); as r) {
      <section class="card" aria-labelledby="profit-title">
        <h2 id="profit-title">{{ monthName(r.month) }}</h2>
        <dl class="details">
          <dt>النقدية المستلمة</dt>
          <dd class="cash">{{ money(r.cashReceivedPiasters) }}</dd>
          @if (r.refundedPiasters > 0) {
            <dt>المردود للطلاب</dt>
            <dd class="refunded">{{ money(r.refundedPiasters) }}</dd>
          }
          <dt>المصروفات</dt>
          <dd class="spent">{{ money(r.expensesPiasters) }}</dd>
          <dt>المصروف للمدرسين</dt>
          <dd class="payouts">{{ money(r.teacherPayoutsPiasters) }}</dd>
          <dt>الصافي</dt>
          <dd class="net" [class.loss]="r.netPiasters < 0">{{ money(r.netPiasters) }}</dd>
        </dl>
        <p class="muted">
          النقدية المستلمة هي الإيصالات المدفوعة خلال الشهر، والمصروفات والمبالغ المصروفة للمدرسين
          والمردود للطلاب هي المسجلة بتاريخ في الشهر. الملغى منها لا يدخل في الحساب.
        </p>
      </section>

      <section class="card" aria-labelledby="categories-title">
        <h2 id="categories-title">المصروفات حسب البند</h2>
        <table appCardLabels class="data categories">
          <thead>
            <tr>
              <th scope="col">البند</th>
              <th scope="col">العدد</th>
              <th scope="col">المبلغ</th>
            </tr>
          </thead>
          <tbody>
            @for (c of r.categories; track c.category) {
              <tr>
                <td>{{ categoryNames[c.category] }}</td>
                <td>{{ c.count }}</td>
                <td>{{ money(c.amountPiasters) }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="3">لا توجد مصروفات في هذا الشهر.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>
    }
  `,
})
export class ProfitReportPage implements OnInit {
  private readonly api = inject(ExpensesApi);
  private readonly today = inject(Clock).today();

  protected readonly categoryNames = expenseCategoryNames;
  protected readonly maxMonth = this.today.slice(0, 7);
  protected readonly month = signal(this.today.slice(0, 7));
  protected readonly report = signal<ProfitReport | null>(null);
  protected readonly error = signal<string | null>(null);

  private request: { unsubscribe(): void } | null = null;

  ngOnInit(): void {
    this.load();
  }

  protected setMonth(value: string): void {
    if (/^\d{4}-\d{2}$/.test(value)) {
      this.month.set(value);
      this.load();
    }
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected monthName(value: string): string {
    return formatMonth(value);
  }

  private load(): void {
    this.request?.unsubscribe();
    this.error.set(null);
    this.request = this.api.profit(this.month()).subscribe({
      next: (report) => this.report.set(report),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }
}
