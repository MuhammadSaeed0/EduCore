import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, inject, signal } from '@angular/core';
import { describeBasis, describeChanges } from '../../core/api/payroll.api';
import { TeacherPayroll, TeachingApi } from '../../core/api/teaching.api';
import { Clock } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { formatDate, formatMoney, formatMonth } from '../../shared/format';
import { MonthPicker } from '../../shared/month-picker';

/** The teacher's own pay for a month: what each group earned them, and what was paid. Read-only. */
@Component({
  selector: 'app-my-pay-page',
  imports: [CardLabelsDirective, MonthPicker],
  template: `
    <div class="page-header">
      <h1>مستحقاتي</h1>
    </div>

    <div class="toolbar">
      <app-month-picker
        label="شهر المستحقات"
        [value]="month()"
        [max]="thisMonth"
        (valueChange)="setMonth($event)"
      />
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (pay(); as p) {
      <section class="card" aria-labelledby="pay-title">
        <h2 id="pay-title">{{ monthName(p.month) }}</h2>
        <dl class="details totals">
          <dt>المستحق</dt>
          <dd>{{ money(p.duePiasters) }}</dd>
          <dt>المصروف</dt>
          <dd>{{ money(p.paidPiasters) }}</dd>
          <dt>الباقي</dt>
          <dd [class.loss]="p.remainingPiasters < 0">{{ money(p.remainingPiasters) }}</dd>
        </dl>

        <table appCardLabels class="data pay-lines">
          <thead>
            <tr>
              <th scope="col">المجموعة</th>
              <th scope="col">طريقة الحساب</th>
              <th scope="col">المستحق</th>
            </tr>
          </thead>
          <tbody>
            @for (l of p.lines; track l.groupId) {
              <tr [attr.data-group]="l.groupId">
                <td>{{ l.groupName }}</td>
                <td>
                  {{ basis(l.rule, l.collectedPiasters, l.sessions) }}
                  @if (changes(l); as text) {
                    <span class="muted pay-changes">{{ text }}</span>
                  }
                </td>
                <td>{{ money(l.duePiasters) }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="3">لا توجد مستحقات لك في هذا الشهر.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <section class="card" aria-labelledby="payouts-title">
        <h2 id="payouts-title">المبالغ المصروفة</h2>
        <table appCardLabels class="data payouts">
          <thead>
            <tr>
              <th scope="col">رقم</th>
              <th scope="col">التاريخ</th>
              <th scope="col">المبلغ</th>
            </tr>
          </thead>
          <tbody>
            @for (o of p.payouts; track o.number) {
              <tr>
                <td>{{ o.number }}</td>
                <td dir="ltr">{{ date(o.paidOn) }}</td>
                <td>{{ money(o.amountPiasters) }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="3">لم يصرف لك شيء عن هذا الشهر بعد.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>
    }
  `,
})
export class MyPayPage implements OnInit {
  private readonly api = inject(TeachingApi);

  protected readonly thisMonth = inject(Clock).today().slice(0, 7);
  protected readonly month = signal(this.thisMonth);
  protected readonly pay = signal<TeacherPayroll | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly basis = describeBasis;
  protected readonly changes = describeChanges;

  ngOnInit(): void {
    this.load();
  }

  protected setMonth(value: string): void {
    this.month.set(value);
    this.load();
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  protected monthName(value: string): string {
    return formatMonth(value);
  }

  private load(): void {
    this.error.set(null);
    this.api.payroll(this.month()).subscribe({
      next: (pay) => this.pay.set(pay),
      error: (error: unknown) => {
        this.pay.set(null);
        this.error.set(readApiFailure(error).general);
      },
    });
  }
}
