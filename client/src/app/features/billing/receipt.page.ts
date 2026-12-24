import { CardLabelsDirective } from '../../shared/card-labels';
import { DOCUMENT } from '@angular/common';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { BillingApi } from '../../core/api/billing.api';
import { Payment } from '../../core/api/models';
import { CentreService } from '../../core/centre.service';
import { ConfirmService } from '../../shared/confirm';
import { failureText, readApiFailure } from '../../shared/errors';
import { amountInWords } from '../../shared/amount-words';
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

/** A payment's receipt, ready to print. Managers can void it; it then stays here marked as voided. */
@Component({
  selector: 'app-receipt-page',
  imports: [CardLabelsDirective, RouterLink],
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

        @if (p.isVoided) {
          <p class="status error">ألغاه {{ p.voidedByName }}. السبب: {{ p.voidReason }}</p>
        }
        @if (centre.centre()?.branding?.receiptFooter; as footer) {
          <p class="footer">{{ footer }}</p>
        }
      </article>

      @if (auth.can(permission.voidReceipts) && !p.isVoided) {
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
