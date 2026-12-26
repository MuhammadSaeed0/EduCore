import {
  Component,
  ElementRef,
  computed,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { BillingApi } from '../../core/api/billing.api';
import { Allocation, Payment, PaymentMethod } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { DateInput } from '../../shared/date-input';
import { failureText, readApiFailure } from '../../shared/errors';
import {
  formatMoney,
  formatMonth,
  parseMoney,
  paymentMethodNames,
  paymentMethods,
} from '../../shared/format';

export const refundReasonMaxLength = 200;

/** What can still be given back out of what the payment put on this month. */
export function refundable(allocation: Allocation): number {
  return allocation.amountPiasters - allocation.refundedPiasters;
}

/**
 * Gives back part or all of what a payment put on one month. Before saving it says what each
 * choice leaves on the student: the month unpaid again, or the rest of it written off.
 */
@Component({
  selector: 'app-refund-dialog',
  imports: [DateInput],
  template: `
    <dialog #dialog class="confirm refund" (close)="onClosed()" aria-labelledby="refund-title">
      @if (open()) {
        <form (submit)="save($event)" novalidate>
          <h2 id="refund-title">رد مبلغ من الإيصال رقم {{ payment().receiptNumber }}</h2>

          @if (choices().length > 1) {
            <label for="refund-charge">من اشتراك</label>
            <select id="refund-charge" (change)="chargeId.set(+$any($event.target).value)">
              @for (a of choices(); track a.chargeId) {
                <option [value]="a.chargeId" [selected]="a.chargeId === chosen()?.chargeId">
                  {{ month(a.month) }} · {{ a.groupName }}
                </option>
              }
            </select>
          }

          @if (chosen(); as a) {
            <label for="refund-amount">المبلغ المردود بالجنيه</label>
            <input
              id="refund-amount"
              inputmode="decimal"
              autocomplete="off"
              aria-describedby="refund-max"
              [value]="amount()"
              (input)="amount.set($any($event.target).value)"
            />
            <p id="refund-max" class="muted">
              أقصى مبلغ يمكن رده من {{ month(a.month) }}: {{ money(max()) }}
            </p>

            <div class="refund-row">
              <label>
                تاريخ الرد
                <app-date-input
                  [value]="refundedOn()"
                  [max]="today"
                  (valueChange)="refundedOn.set($event)"
                />
              </label>
              <label>
                طريقة الرد
                <select id="refund-method" (change)="method.set($any(+$any($event.target).value))">
                  @for (m of methods; track m) {
                    <option [value]="m" [selected]="m === method()">{{ methodNames[m] }}</option>
                  }
                </select>
              </label>
            </div>

            <label for="refund-reason">سبب الرد</label>
            <input
              id="refund-reason"
              [maxLength]="reasonMaxLength"
              [value]="reason()"
              (input)="reason.set($any($event.target).value)"
            />

            <fieldset class="refund-rest">
              <legend>اعتبار الباقي خصم؟</legend>
              <label class="toggle">
                <input
                  type="radio"
                  name="refund-rest"
                  value="no"
                  [checked]="!discount()"
                  (change)="discount.set(false)"
                />
                لا، يرجع المبلغ مستحقًا على الطالب
              </label>
              <label class="toggle">
                <input
                  type="radio"
                  name="refund-rest"
                  value="yes"
                  [checked]="discount()"
                  (change)="discount.set(true)"
                />
                نعم، ولا يُطالَب الطالب بشيء عن هذا الشهر
              </label>
            </fieldset>

            @if (outcome(); as text) {
              <p class="status refund-outcome" aria-live="polite">{{ text }}</p>
            }
          }

          @if (error(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          <div class="actions">
            <button type="submit" class="danger" [disabled]="busy()">رد المبلغ</button>
            <button type="button" class="secondary" (click)="close()">رجوع</button>
          </div>
        </form>
      }
    </dialog>
  `,
})
export class RefundDialog {
  readonly payment = input.required<Payment>();
  /** The payment as it is after the refund. */
  readonly refunded = output<Payment>();

  private readonly api = inject(BillingApi);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  protected readonly today = inject(Clock).today();

  protected readonly reasonMaxLength = refundReasonMaxLength;
  protected readonly methods = paymentMethods;
  protected readonly methodNames = paymentMethodNames;

  protected readonly open = signal(false);
  protected readonly chargeId = signal<number | null>(null);
  protected readonly amount = signal('');
  protected readonly refundedOn = signal('');
  protected readonly method = signal<PaymentMethod>(1);
  protected readonly reason = signal('');
  protected readonly discount = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly choices = computed(() =>
    this.payment().allocations.filter((a) => refundable(a) > 0),
  );
  protected readonly chosen = computed(
    () => this.choices().find((a) => a.chargeId === this.chargeId()) ?? this.choices()[0] ?? null,
  );
  protected readonly max = computed(() => {
    const allocation = this.chosen();
    return allocation ? refundable(allocation) : 0;
  });
  /** The amount typed, when it can be given back. */
  private readonly valid = computed(() => {
    const amount = parseMoney(this.amount());
    return amount !== null && amount > 0 && amount <= this.max() ? amount : null;
  });
  protected readonly outcome = computed(() => {
    const allocation = this.chosen();
    const amount = this.valid();
    if (!allocation || amount === null) {
      return null;
    }
    const rest = formatMoney(allocation.chargeRemainingPiasters + amount);
    const month = formatMonth(allocation.month);
    return this.discount()
      ? `لن يبقى على الطالب شيء عن ${month}، ويُسجَّل ${rest} خصمًا.`
      : `سيصبح الباقي على الطالب عن ${month}: ${rest}.`;
  });

  show(): void {
    this.chargeId.set(null);
    this.amount.set('');
    this.refundedOn.set(this.today);
    this.method.set(1);
    this.reason.set('');
    this.discount.set(false);
    this.error.set(null);
    this.open.set(true);
    this.dialog().nativeElement.showModal?.();
  }

  protected close(): void {
    this.dialog().nativeElement.close?.();
    this.open.set(false);
  }

  /** Closed by the browser as well (Escape). */
  protected onClosed(): void {
    this.open.set(false);
  }

  protected save(event: Event): void {
    event.preventDefault();
    const allocation = this.chosen();
    if (this.busy() || !allocation) {
      return;
    }
    const amount = this.valid();
    if (amount === null) {
      this.error.set(`اكتب مبلغًا بالجنيه لا يزيد على ${formatMoney(this.max())}.`);
      return;
    }
    const reason = this.reason().trim();
    if (!reason) {
      this.error.set('اكتب سبب الرد.');
      return;
    }
    if (!this.refundedOn()) {
      this.error.set('اكتب تاريخ الرد.');
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    this.api
      .refund(this.payment().id, {
        chargeId: allocation.chargeId,
        amountPiasters: amount,
        refundedOn: this.refundedOn(),
        reason,
        method: this.method(),
        discountRemainder: this.discount(),
      })
      .subscribe({
        next: (payment) => {
          this.busy.set(false);
          this.close();
          this.refunded.emit(payment);
        },
        error: (error: unknown) => {
          this.busy.set(false);
          this.error.set(
            readApiFailure(error).fields['discountRemainder']
              ? 'شهر هذا الاشتراك مقفول، فلا يمكن تسجيل خصم عليه. اختر "لا" أو أعد فتح الشهر أولًا.'
              : failureText(error),
          );
        },
      });
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected month(value: string): string {
    return formatMonth(value);
  }
}
