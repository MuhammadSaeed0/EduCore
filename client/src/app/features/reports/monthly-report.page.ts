import { CardLabelsDirective } from '../../shared/card-labels';
import { MonthPicker } from '../../shared/month-picker';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BillingApi } from '../../core/api/billing.api';
import { MethodLine, MonthlyReport } from '../../core/api/models';
import { Clock, nextMonth } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import {
  cashPiasters,
  formatMoney,
  formatMonth,
  paymentMethodNames,
  usedMethods,
} from '../../shared/format';
import { ReportTabsComponent } from './report-tabs';

/** One month's money: charges and what was collected for them, cash received, per group and teacher. */
@Component({
  selector: 'app-monthly-report-page',
  imports: [CardLabelsDirective, MonthPicker, RouterLink, ReportTabsComponent],
  template: `
    <h1>التقرير الشهري</h1>
    <app-report-tabs />

    <div class="toolbar">
      <label>
        الشهر
        <app-month-picker [value]="month()" [max]="maxMonth" (valueChange)="setMonth($event)" />
      </label>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (report(); as r) {
      <section class="card" aria-labelledby="summary-title">
        <h2 id="summary-title">{{ monthName(r.month) }}</h2>
        <dl class="details">
          <dt>عدد الاشتراكات</dt>
          <dd>{{ r.charges }}</dd>
          <dt>قيمة الاشتراكات</dt>
          <dd>{{ money(r.amountPiasters) }}</dd>
          <dt>الخصومات</dt>
          <dd>{{ money(r.discountPiasters) }}</dd>
          <dt>المطلوب بعد الخصم</dt>
          <dd>{{ money(r.netPiasters) }}</dd>
          <dt>المحصل من اشتراكات الشهر</dt>
          <dd>{{ money(r.collectedPiasters) }}</dd>
          <dt>الباقي من اشتراكات الشهر</dt>
          <dd>{{ money(r.remainingPiasters) }}</dd>
          <dt>المستلم في الشهر</dt>
          <dd>{{ money(r.cashReceivedPiasters) }}</dd>
          @if (r.refundedPiasters > 0) {
            <dt>المردود للطلاب في الشهر</dt>
            <dd class="refunded">{{ money(r.refundedPiasters) }}</dd>
            <dt>صافي المستلم</dt>
            <dd class="received-net" [class.loss]="r.cashReceivedPiasters < r.refundedPiasters">
              {{ money(r.cashReceivedPiasters - r.refundedPiasters) }}
            </dd>
          }
          <dt>منه نقدي</dt>
          <dd class="cash">{{ money(cashOf(r.methods)) }}</dd>
          <dt>عدد الإيصالات</dt>
          <dd>{{ r.payments }} · الملغاة {{ r.voidedPayments }}</dd>
        </dl>
        <p class="muted">
          المحصل هو ما دُفع لاشتراكات هذا الشهر في أي وقت. المستلم هو كل ما دُفع خلال الشهر، أيًّا كانت
          الشهور التي دُفع عنها وأيًّا كانت طريقة الدفع. الإيصالات الملغاة لا تدخل في الحساب. المبلغ
          المردود يُحسب في الشهر الذي رُد فيه.
        </p>
      </section>

      <section class="card" aria-labelledby="methods-title">
        <h2 id="methods-title">المستلم حسب طريقة الدفع</h2>
        <table appCardLabels class="data methods">
          <thead>
            <tr>
              <th scope="col">طريقة الدفع</th>
              <th scope="col">عدد الإيصالات</th>
              <th scope="col">المبلغ</th>
              @if (r.refundedPiasters > 0) {
                <th scope="col">المردود</th>
              }
            </tr>
          </thead>
          <tbody>
            @for (line of used(r.methods); track line.method) {
              <tr [attr.data-method]="line.method">
                <td>{{ methodNames[line.method] }}</td>
                <td>{{ line.payments }}</td>
                <td>{{ money(line.amountPiasters) }}</td>
                @if (r.refundedPiasters > 0) {
                  <td>{{ money(line.refundedPiasters) }}</td>
                }
              </tr>
            } @empty {
              <tr>
                <td colspan="3">لم تُستلم مدفوعات في هذا الشهر.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <section class="card" aria-labelledby="groups-title">
        <h2 id="groups-title">حسب المجموعة</h2>
        <table appCardLabels class="data groups">
          <thead>
            <tr>
              <th scope="col">المجموعة</th>
              <th scope="col">المدرس</th>
              <th scope="col">الاشتراكات</th>
              <th scope="col">المطلوب</th>
              <th scope="col">المحصل</th>
              <th scope="col">الباقي</th>
            </tr>
          </thead>
          <tbody>
            @for (g of r.groups; track g.groupId) {
              <tr>
                <td>
                  <a [routerLink]="['/groups', g.groupId]">{{ g.groupName }}</a>
                </td>
                <td>{{ g.teacherName }}</td>
                <td>{{ g.charges }}</td>
                <td>{{ money(g.netPiasters) }}</td>
                <td>{{ money(g.collectedPiasters) }}</td>
                <td>{{ money(g.remainingPiasters) }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="6">لا توجد اشتراكات لهذا الشهر.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <section class="card" aria-labelledby="teachers-title">
        <h2 id="teachers-title">حسب المدرس</h2>
        <table appCardLabels class="data teachers">
          <thead>
            <tr>
              <th scope="col">المدرس</th>
              <th scope="col">المجموعات</th>
              <th scope="col">المطلوب</th>
              <th scope="col">المحصل</th>
              <th scope="col">الباقي</th>
            </tr>
          </thead>
          <tbody>
            @for (t of r.teachers; track t.teacherId) {
              <tr>
                <td>{{ t.teacherName }}</td>
                <td>{{ t.groups }}</td>
                <td>{{ money(t.netPiasters) }}</td>
                <td>{{ money(t.collectedPiasters) }}</td>
                <td>{{ money(t.remainingPiasters) }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="5">لا توجد بيانات.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>
    }
  `,
})
export class MonthlyReportPage implements OnInit {
  private readonly api = inject(BillingApi);
  private readonly today = inject(Clock).today();

  protected readonly maxMonth = nextMonth(this.today.slice(0, 7));
  protected readonly month = signal(this.today.slice(0, 7));
  protected readonly report = signal<MonthlyReport | null>(null);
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

  protected readonly methodNames = paymentMethodNames;

  protected cashOf(lines: MethodLine[]): number {
    return cashPiasters(lines);
  }

  protected used(lines: MethodLine[]): MethodLine[] {
    return usedMethods(lines);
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
    this.request = this.api.monthly(this.month()).subscribe({
      next: (report) => this.report.set(report),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }
}
