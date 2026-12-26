import { CardLabelsDirective } from '../../shared/card-labels';
import { DOCUMENT } from '@angular/common';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { BillingApi } from '../../core/api/billing.api';
import { Payment, Refund } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { ConfirmService } from '../../shared/confirm';
import { failureText, readApiFailure } from '../../shared/errors';
import { amountInWords } from '../../shared/amount-words';
import { RefundDialog, refundable } from './refund-dialog';
import { formatDate, formatMoney, formatMonth, paymentMethodNames } from '../../shared/format';

export const voidReasonMaxLength = 200;

type Paper = 'a5' | 'thermal';

const paperKey = 'educore.receiptPaper';

const pageSizes: Record<Paper, string> = {
  a5: '@page { size: A5; margin: 10mm; }',
  thermal: '@page { size: 80mm auto; margin: 2mm; }',
};

function readPaper(): Paper {
  try {
    return localStorage.getItem(paperKey) === 'thermal' ? 'thermal' : 'a5';
  } catch {
    return 'a5';
  }
}

/**
 * A payment's receipt, ready to print. Managers can void it; it then stays here marked as voided.
 * They can also give part of it back; the refunds show under it and print with it.
 */
@Component({
  selector: 'app-receipt-page',
  imports: [CardLabelsDirective, RouterLink, RefundDialog],
  template: `
    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (payment(); as p) {
      <p class="no-print"><a [routerLink]="['/students', p.studentId]">العودة إلى الطالب</a></p>
      <div class="receipt-toolbar no-print">
        <label class="paper">
          حجم الطباعة
          <select [value]="paper()" (change)="setPaper($any($event.target).value)">
            <option value="a5">ورق A5</option>
            <option value="thermal">طابعة إيصالات 80 مم</option>
          </select>
        </label>
        <button type="button" (click)="print()">طباعة</button>
        @if (auth.can(permission.payments)) {
          <a
            class="button secondary"
            routerLink="/payments/new"
            [queryParams]="{ studentId: p.studentId }"
            >دفعة أخرى</a
          >
        }
        @if (canRefund()) {
          <button type="button" class="secondary" (click)="refundDialog.show()">رد مبلغ</button>
        }
      </div>

      <article
        class="card receipt"
        [class.voided]="p.isVoided"
        [class.thermal]="paper() === 'thermal'"
        aria-labelledby="receipt-title"
      >
        <header>
          @if (centre.centre()?.branding?.logoUrl; as logo) {
            <img class="logo" [src]="logo" alt="" />
          }
          <p class="centre-name">{{ centre.centre()?.name }}</p>
          @if (contact(); as line) {
            <p class="contact">{{ line }}</p>
          }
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
          <dt>طريقة الدفع</dt>
          <dd class="payment-method">{{ methodNames[p.method] }}</dd>
          @if (p.reference) {
            <dt>رقم العملية</dt>
            <dd class="payment-reference" dir="ltr">{{ p.reference }}</dd>
          }
          <dt>استلم المبلغ</dt>
          <dd>{{ p.recordedByName }}</dd>
          @if (p.notes) {
            <dt>ملاحظات</dt>
            <dd>{{ p.notes }}</dd>
          }
        </dl>

        <table appCardLabels class="data">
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
        @if (centre.centre()?.currency === 'EGP') {
          <p class="in-words">{{ inWords(p.amountPiasters) }}</p>
        }

        @if (p.refunds.length > 0) {
          <h2 class="refunds-title">مبالغ رُدت من هذا الإيصال</h2>
          <table appCardLabels class="data refunds">
            <thead>
              <tr>
                <th scope="col">تاريخ الرد</th>
                <th scope="col">البيان</th>
                <th scope="col">المبلغ</th>
              </tr>
            </thead>
            <tbody>
              @for (r of p.refunds; track r.id) {
                <tr>
                  <td dir="ltr">{{ date(r.refundedOn) }}</td>
                  <td>
                    <span>{{ refundText(r) }}</span>
                  </td>
                  <td>{{ money(r.amountPiasters) }}</td>
                </tr>
              }
            </tbody>
          </table>
          <p class="total after-refunds">
            الصافي بعد الرد: {{ money(p.amountPiasters - p.refundedPiasters) }}
          </p>
        }

        @if (p.isVoided) {
          <p class="status error">ألغاه {{ p.voidedByName }}. السبب: {{ p.voidReason }}</p>
        }
        @if (centre.centre()?.branding?.receiptFooter; as footer) {
          <p class="footer">{{ footer }}</p>
        }
      </article>

      <app-refund-dialog
        #refundDialog
        class="no-print"
        [payment]="p"
        (refunded)="payment.set($event)"
      />

      @if (auth.can(permission.voidReceipts) && !p.isVoided && p.refunds.length > 0) {
        <p class="muted no-print cannot-void">
          لا يمكن إلغاء هذا الإيصال لأن جزءًا منه رُد. لو كان الرد بالخطأ، سجّل دفعة جديدة بالمبلغ.
        </p>
      } @else if (auth.can(permission.voidReceipts) && !p.isVoided) {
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
export class ReceiptPage implements OnInit, OnDestroy {
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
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
  /** Paper size for printing; remembered on this device, which has its own printer. */
  protected readonly paper = signal<Paper>(readPaper());
  protected readonly contact = computed(() => {
    const c = this.centre.centre();
    return [c?.address, c?.phone].filter(Boolean).join(' · ');
  });
  /** Giving money back is for managers, and never part of the employees' permissions. */
  protected readonly canRefund = computed(() => {
    const p = this.payment();
    return (
      p !== null &&
      !p.isVoided &&
      this.auth.isManager() &&
      p.allocations.some((a) => refundable(a) > 0)
    );
  });
  private readonly doc = inject(DOCUMENT);
  private pageStyle: HTMLStyleElement | null = null;

  ngOnDestroy(): void {
    this.pageStyle?.remove();
  }

  ngOnInit(): void {
    this.api.payment(this.id).subscribe({
      next: (payment) => this.payment.set(payment),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected setPaper(value: string): void {
    const paper: Paper = value === 'thermal' ? 'thermal' : 'a5';
    this.paper.set(paper);
    try {
      localStorage.setItem(paperKey, paper);
    } catch {
      // Storage may be unavailable (private mode); the choice then lasts for this page only.
    }
  }

  protected print(): void {
    // @page cannot depend on a class, so the page size is set just before printing.
    this.pageStyle ??= this.doc.head.appendChild(this.doc.createElement('style'));
    this.pageStyle.textContent = pageSizes[this.paper()];
    window.print();
  }

  protected refundText(refund: Refund): string {
    const how = `${formatMonth(refund.month)} · ${paymentMethodNames[refund.method]}`;
    return `${how}. ${refund.reason}. سلّمه ${refund.recordedByName}.`;
  }

  protected inWords(piasters: number): string {
    return amountInWords(piasters);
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

  protected readonly methodNames = paymentMethodNames;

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
