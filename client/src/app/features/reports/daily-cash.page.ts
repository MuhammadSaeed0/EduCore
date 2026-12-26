import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BillingApi } from '../../core/api/billing.api';
import { DailyCashReport, MethodLine } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { failureText } from '../../shared/errors';
import {
  cashPiasters,
  formatDate,
  formatDateTime,
  formatMoney,
  paymentMethodNames,
  usedMethods,
} from '../../shared/format';
import { ReportTabsComponent } from './report-tabs';
import { DateInput } from '../../shared/date-input';

/** One day's cash: the payments received that day, by who took them, for closing the drawer. */
@Component({
  selector: 'app-daily-cash-page',
  imports: [DateInput, CardLabelsDirective, RouterLink, ReportTabsComponent],
  template: `
    <h1>خزنة اليوم</h1>
    <app-report-tabs />

    <div class="toolbar">
      <label>
        اليوم
        <app-date-input [value]="date()" [max]="today" (valueChange)="setDate($event)" />
      </label>
      <button type="button" (click)="print()" [disabled]="!report()">طباعة</button>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (report(); as r) {
      <section class="card" aria-labelledby="daily-title">
        <h2 id="daily-title">{{ day(r.date) }}</h2>
        <dl class="details">
          <dt>المستلم</dt>
          <dd class="received">{{ money(r.receivedPiasters) }}</dd>
          <dt>منه نقدي في الدرج</dt>
          <dd class="cash">{{ money(cashOf(r.methods)) }}</dd>
          <dt>عدد الإيصالات</dt>
          <dd class="payments">{{ r.payments }}</dd>
          @if (r.voidedPayments > 0) {
            <dt>إيصالات ملغاة</dt>
            <dd class="voided">{{ r.voidedPayments }}</dd>
          }
          @if (r.refundedPiasters > 0) {
            <dt>المردود للطلاب</dt>
            <dd class="refunded">{{ money(r.refundedPiasters) }}</dd>
          }
          @if (r.expensesPiasters !== null) {
            <dt>المصروفات</dt>
            <dd class="spent">{{ money(r.expensesPiasters) }}</dd>
          }
          @if (r.payoutsPiasters !== null) {
            <dt>المصروف للمدرسين</dt>
            <dd class="payouts">{{ money(r.payoutsPiasters) }}</dd>
          }
          @if (hasOutgoing()) {
            <dt>الصافي</dt>
            <dd class="net" [class.loss]="r.netPiasters < 0">{{ money(r.netPiasters) }}</dd>
          }
        </dl>
        <p class="muted">
          الحساب بتاريخ الدفع المكتوب في الإيصال. الإيصالات الملغاة لا تدخل في المستلم. المبلغ
          المردود يُحسب في يوم رده، ويُخصم من النقدي لو رُد نقدًا.
        </p>
      </section>

      <section class="card" aria-labelledby="methods-title">
        <h2 id="methods-title">حسب طريقة الدفع</h2>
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
                <td colspan="3">لم تُستلم مدفوعات في هذا اليوم.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <section class="card" aria-labelledby="recorders-title">
        <h2 id="recorders-title">حسب الموظف</h2>
        <table appCardLabels class="data recorders">
          <thead>
            <tr>
              <th scope="col">الموظف</th>
              <th scope="col">عدد الإيصالات</th>
              <th scope="col">المبلغ</th>
            </tr>
          </thead>
          <tbody>
            @for (line of r.recorders; track line.userId) {
              <tr [attr.data-user]="line.userId">
                <td>{{ line.name }}</td>
                <td>{{ line.payments }}</td>
                <td>{{ money(line.amountPiasters) }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="3">لم تُستلم مدفوعات في هذا اليوم.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      <section class="card" aria-labelledby="receipts-title">
        <h2 id="receipts-title">الإيصالات</h2>
        <table appCardLabels class="data receipts">
          <thead>
            <tr>
              <th scope="col">رقم الإيصال</th>
              <th scope="col">الطالب</th>
              <th scope="col">المبلغ</th>
              <th scope="col">طريقة الدفع</th>
              <th scope="col">الموظف</th>
              <th scope="col">وقت التسجيل</th>
            </tr>
          </thead>
          <tbody>
            @for (p of r.receipts; track p.id) {
              <tr [attr.data-payment]="p.id" [class.voided]="p.isVoided">
                <td>
                  <a [routerLink]="['/payments', p.id]">{{ p.receiptNumber }}</a>
                  @if (p.isVoided) {
                    <span class="badge">ملغى</span>
                  }
                </td>
                <td>{{ p.studentName }}</td>
                <td>{{ money(p.amountPiasters) }}</td>
                <td>{{ methodNames[p.method] }}</td>
                <td>{{ p.recordedByName }}</td>
                <td dir="ltr">{{ time(p.createdAtUtc) }}</td>
              </tr>
            } @empty {
              <tr>
                <td colspan="6">لا توجد إيصالات في هذا اليوم.</td>
              </tr>
            }
          </tbody>
        </table>
      </section>

      @if (r.refunds.length > 0) {
        <section class="card" aria-labelledby="refunds-title">
          <h2 id="refunds-title">المبالغ المردودة</h2>
          <table appCardLabels class="data refunds">
            <thead>
              <tr>
                <th scope="col">رقم الإيصال</th>
                <th scope="col">الطالب</th>
                <th scope="col">المبلغ</th>
                <th scope="col">طريقة الرد</th>
                <th scope="col">السبب</th>
                <th scope="col">الموظف</th>
                <th scope="col">وقت التسجيل</th>
              </tr>
            </thead>
            <tbody>
              @for (f of r.refunds; track f.id) {
                <tr [attr.data-refund]="f.id">
                  <td>
                    <a [routerLink]="['/payments', f.paymentId]">{{ f.receiptNumber }}</a>
                  </td>
                  <td>{{ f.studentName }}</td>
                  <td>{{ money(f.amountPiasters) }}</td>
                  <td>{{ methodNames[f.method] }}</td>
                  <td>{{ f.reason }}</td>
                  <td>{{ f.recordedByName }}</td>
                  <td dir="ltr">{{ time(f.createdAtUtc) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </section>
      }
    }
  `,
})
export class DailyCashPage implements OnInit {
  private readonly api = inject(BillingApi);

  protected readonly today = inject(Clock).today();
  protected readonly date = signal(this.today);
  protected readonly report = signal<DailyCashReport | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly hasOutgoing = computed(() => {
    const r = this.report();
    return (
      r !== null &&
      (r.refundedPiasters > 0 || r.expensesPiasters !== null || r.payoutsPiasters !== null)
    );
  });

  private request: { unsubscribe(): void } | null = null;

  ngOnInit(): void {
    this.load();
  }

  protected setDate(value: string): void {
    if (/^\d{4}-\d{2}-\d{2}$/.test(value)) {
      this.date.set(value);
      this.load();
    }
  }

  protected print(): void {
    window.print();
  }

  protected readonly methodNames = paymentMethodNames;

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected cashOf(lines: MethodLine[]): number {
    return cashPiasters(lines);
  }

  protected used(lines: MethodLine[]): MethodLine[] {
    return usedMethods(lines);
  }

  protected day(value: string): string {
    return formatDate(value);
  }

  /** The time of day it was recorded, Cairo time. */
  protected time(utc: string): string {
    return formatDateTime(utc).slice(11);
  }

  private load(): void {
    this.request?.unsubscribe();
    this.error.set(null);
    this.report.set(null);
    this.request = this.api.daily(this.date()).subscribe({
      next: (report) => this.report.set(report),
      error: (error: unknown) => this.error.set(failureText(error)),
    });
  }
}
