import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { BillingApi } from '../../core/api/billing.api';
import { Payment } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { ConfirmService } from '../../shared/confirm';
import { failureText, readApiFailure } from '../../shared/errors';
import { formatDate, formatMoney, formatMonth } from '../../shared/format';

export const voidReasonMaxLength = 200;

/** A payment's receipt, ready to print. Managers can void it; it then stays here marked as voided. */
@Component({
  selector: 'app-receipt-page',
  imports: [RouterLink],
  template: `
    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (payment(); as p) {
      <div class="page-header no-print">
        <p><a [routerLink]="['/students', p.studentId]">العودة إلى الطالب</a></p>
        <div class="actions">
          <button type="button" (click)="print()">طباعة</button>
          <a
            class="button secondary"
            routerLink="/payments/new"
            [queryParams]="{ studentId: p.studentId }"
            >دفعة أخرى</a
          >
        </div>
      </div>

      <article class="card receipt" [class.voided]="p.isVoided" aria-labelledby="receipt-title">
        <header>
          <p class="centre-name">{{ centre.centre()?.name }}</p>
          <h1 id="receipt-title">
            إيصال رقم <span dir="ltr">{{ p.receiptNumber }}</span>
            @if (p.isVoided) {
              <span class="badge">ملغي</span>
            }
          </h1>
        </header>

        <dl class="details">
          <dt>الطالب</dt>
          <dd>{{ p.studentName }}</dd>
          <dt>تاريخ الدفع</dt>
          <dd dir="ltr">{{ date(p.paidOn) }}</dd>
          <dt>استلم المبلغ</dt>
          <dd>{{ p.recordedByName }}</dd>
          @if (p.notes) {
            <dt>ملاحظات</dt>
            <dd>{{ p.notes }}</dd>
          }
        </dl>

        <table class="data">
          <thead>
            <tr>
              <th scope="col">الشهر</th>
              <th scope="col">المجموعة</th>
              <th scope="col">المبلغ</th>
            </tr>
          </thead>
          <tbody>
            @for (a of p.allocations; track a.chargeId) {
              <tr>
                <td>{{ month(a.month) }}</td>
                <td>{{ a.groupName }}</td>
                <td>{{ money(a.amountPiasters) }}</td>
              </tr>
            }
          </tbody>
        </table>
        <p class="total">الإجمالي: {{ money(p.amountPiasters) }}</p>

        @if (p.isVoided) {
          <p class="status error">ألغاه {{ p.voidedByName }}. السبب: {{ p.voidReason }}</p>
        }
      </article>

      @if (auth.isManager() && !p.isVoided) {
        <section class="card no-print" aria-labelledby="void-title">
          <h2 id="void-title">إلغاء الإيصال</h2>
          <p class="muted">
            يبقى الإيصال في السجل مع علامة "ملغي"، ويرجع المبلغ غير مدفوع على الاشتراكات.
          </p>
          <label for="void-reason">سبب الإلغاء</label>
          <input
            id="void-reason"
            [maxLength]="reasonMaxLength"
            [value]="reason()"
            (input)="reason.set($any($event.target).value)"
          />
          @if (voidError(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          <div class="actions">
            <button type="button" class="danger" (click)="voidPayment(p)" [disabled]="busy()">
              إلغاء الإيصال
            </button>
          </div>
        </section>
      }
    }
  `,
})
export class ReceiptPage implements OnInit {
  protected readonly auth = inject(AuthService);
  protected readonly centre = inject(CentreService);
  private readonly api = inject(BillingApi);
  private readonly confirm = inject(ConfirmService);
  private readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly reasonMaxLength = voidReasonMaxLength;
  protected readonly payment = signal<Payment | null>(null);
  protected readonly reason = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly voidError = signal<string | null>(null);

  ngOnInit(): void {
    this.api.payment(this.id).subscribe({
      next: (payment) => this.payment.set(payment),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected print(): void {
    window.print();
  }

  protected async voidPayment(payment: Payment): Promise<void> {
    const reason = this.reason().trim();
    if (!reason) {
      this.voidError.set('اكتب سبب الإلغاء.');
      return;
    }
    if (
      this.busy() ||
      !(await this.confirm.ask(`إلغاء الإيصال رقم ${payment.receiptNumber}؟`, 'إلغاء الإيصال'))
    ) {
      return;
    }
    this.busy.set(true);
    this.voidError.set(null);
    this.api.void(payment.id, reason).subscribe({
      next: (voided) => {
        this.busy.set(false);
        this.payment.set(voided);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.voidError.set(failureText(error));
      },
    });
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected month(value: string): string {
    return formatMonth(value);
  }

  protected date(value: string): string {
    return formatDate(value);
  }
}
