import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { BillingApi } from '../../core/api/billing.api';
import { PaymentMethod, StudentBalance, StudentListItem } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { failureText, readApiFailure } from '../../shared/errors';
import {
  formatMoney,
  formatMonth,
  moneyInput,
  parseMoney,
  paymentMethodNames,
  paymentMethods,
} from '../../shared/format';
import { StudentPickerComponent } from '../../shared/student-picker';
import { DateInput } from '../../shared/date-input';

export const paymentNotesMaxLength = 500;
export const paymentReferenceMaxLength = 100;

/** Records a payment: the amount is split over the student's unpaid charges, oldest first. */
@Component({
  selector: 'app-payment-form-page',
  imports: [DateInput, CardLabelsDirective, RouterLink, StudentPickerComponent],
  template: `
    <h1>تسجيل دفعة</h1>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (balance(); as b) {
      <section class="card">
        <h2>
          <a [routerLink]="['/students', b.studentId]">{{ b.studentName }}</a>
        </h2>
        <dl class="details">
          <dt>المستحق حتى الآن</dt>
          <dd>{{ money(b.duePiasters) }}</dd>
          <dt>اشتراكات شهور قادمة</dt>
          <dd>{{ money(b.upcomingPiasters) }}</dd>
        </dl>
      </section>

      @if (openCharges().length === 0) {
        <p class="status">لا توجد اشتراكات غير مدفوعة لهذا الطالب.</p>
      } @else {
        <form class="card form-stack" (submit)="$event.preventDefault(); submit()" novalidate>
          <label for="payment-total">المبلغ المدفوع بالجنيه</label>
          <input
            id="payment-total"
            inputmode="decimal"
            autocomplete="off"
            [value]="totalText()"
            (input)="distribute($any($event.target).value)"
          />
          <p class="muted">يتوزع المبلغ على الاشتراكات من الأقدم للأحدث، ويمكن تعديل التوزيع.</p>

          <table appCardLabels class="data">
            <thead>
              <tr>
                <th scope="col">الشهر</th>
                <th scope="col">المجموعة</th>
                <th scope="col">الباقي</th>
                <th scope="col">المدفوع الآن</th>
              </tr>
            </thead>
            <tbody>
              @for (c of openCharges(); track c.id) {
                <tr>
                  <td>{{ month(c.month) }}</td>
                  <td>{{ c.groupName }}</td>
                  <td>{{ money(c.remainingPiasters) }}</td>
                  <td>
                    <input
                      class="amount"
                      inputmode="decimal"
                      autocomplete="off"
                      [attr.aria-label]="
                        'المدفوع الآن لاشتراك ' + month(c.month) + ' ' + c.groupName
                      "
                      [value]="amounts()[c.id] ?? ''"
                      (input)="setAmount(c.id, $any($event.target).value)"
                    />
                    @if (lineErrors()[c.id]; as message) {
                      <span class="field-error">{{ message }}</span>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
          <p class="total">الإجمالي: {{ money(totalPiasters()) }}</p>

          <label for="payment-date">تاريخ الدفع</label>
          <app-date-input
            inputId="payment-date"
            [max]="today"
            [value]="paidOn()"
            (valueChange)="paidOn.set($event)"
          />
          <label for="payment-method">طريقة الدفع</label>
          <select id="payment-method" (change)="setMethod($any($event.target).value)">
            @for (m of methods; track m) {
              <option [value]="m" [selected]="m === method()">{{ methodNames[m] }}</option>
            }
          </select>
          @if (method() !== 1) {
            <label for="payment-reference">رقم العملية أو المرجع (اختياري)</label>
            <input
              id="payment-reference"
              dir="ltr"
              autocomplete="off"
              [maxLength]="referenceMaxLength"
              [value]="reference()"
              (input)="reference.set($any($event.target).value)"
            />
          }
          <label for="payment-notes">ملاحظات</label>
          <textarea
            id="payment-notes"
            rows="2"
            [maxLength]="notesMaxLength"
            [value]="notes()"
            (input)="notes.set($any($event.target).value)"
          ></textarea>

          @if (formError(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          <div class="actions">
            <button type="submit" [disabled]="saving()">
              {{ saving() ? 'جار الحفظ…' : 'حفظ وطباعة الإيصال' }}
            </button>
            <a class="button secondary" [routerLink]="['/students', b.studentId]">إلغاء</a>
          </div>
        </form>
      }
    } @else if (!studentId()) {
      <section class="card">
        <app-student-picker label="اختر الطالب" inputId="payment-student" (picked)="pick($event)" />
      </section>
    }
  `,
})
export class PaymentFormPage implements OnInit {
  private readonly api = inject(BillingApi);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly today = inject(Clock).today();
  protected readonly notesMaxLength = paymentNotesMaxLength;
  protected readonly referenceMaxLength = paymentReferenceMaxLength;
  protected readonly methods = paymentMethods;
  protected readonly methodNames = paymentMethodNames;
  /** Most payments are cash. */
  protected readonly method = signal<PaymentMethod>(1);

  protected setMethod(value: string): void {
    this.method.set(Number(value) as PaymentMethod);
  }
  protected readonly reference = signal('');
  protected readonly studentId = signal<number | null>(null);
  protected readonly balance = signal<StudentBalance | null>(null);
  protected readonly amounts = signal<Record<number, string>>({});
  protected readonly totalText = signal('');
  /** A payment is almost always taken today. */
  protected readonly paidOn = signal(this.today);
  protected readonly notes = signal('');
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formError = signal<string | null>(null);
  protected readonly lineErrors = signal<Record<number, string>>({});

  /** Unpaid charges, oldest month first. */
  protected readonly openCharges = computed(() =>
    (this.balance()?.charges ?? [])
      .filter((c) => c.remainingPiasters > 0)
      .sort((a, b) => a.month.localeCompare(b.month) || a.groupName.localeCompare(b.groupName)),
  );

  protected readonly totalPiasters = computed(() =>
    Object.values(this.amounts()).reduce((sum, text) => sum + (parseMoney(text) ?? 0), 0),
  );

  ngOnInit(): void {
    const id = Number(this.route.snapshot.queryParamMap.get('studentId'));
    if (Number.isInteger(id) && id > 0) {
      this.load(id);
    }
  }

  protected pick(student: StudentListItem): void {
    void this.router.navigate([], { queryParams: { studentId: student.id } });
    this.load(student.id);
  }

  /** Spreads a total over the open charges, oldest first. */
  protected distribute(text: string): void {
    this.totalText.set(text);
    this.lineErrors.set({});
    this.formError.set(null);
    const total = parseMoney(text);
    if (total === null) {
      this.amounts.set({});
      if (text.trim()) {
        this.formError.set('اكتب المبلغ بالجنيه، بحد أقصى رقمين بعد العلامة العشرية.');
      }
      return;
    }

    let left = total;
    const amounts: Record<number, string> = {};
    for (const charge of this.openCharges()) {
      const amount = Math.min(left, charge.remainingPiasters);
      if (amount > 0) {
        amounts[charge.id] = moneyInput(amount);
        left -= amount;
      }
    }
    this.amounts.set(amounts);
    if (left > 0) {
      this.formError.set(`المبلغ أكبر من المستحق بـ ${formatMoney(left)}.`);
    }
  }

  protected setAmount(chargeId: number, text: string): void {
    this.amounts.update((amounts) => ({ ...amounts, [chargeId]: text }));
    this.lineErrors.update((errors) => ({ ...errors, [chargeId]: '' }));
    this.totalText.set(moneyInput(this.totalPiasters()));
    this.formError.set(null);
  }

  protected submit(): void {
    const balance = this.balance();
    if (!balance || this.saving()) {
      return;
    }

    const allocations: { chargeId: number; amountPiasters: number }[] = [];
    const errors: Record<number, string> = {};
    for (const charge of this.openCharges()) {
      const text = (this.amounts()[charge.id] ?? '').trim();
      if (!text) {
        continue;
      }
      const amount = parseMoney(text);
      if (amount === null) {
        errors[charge.id] = 'مبلغ غير صحيح.';
      } else if (amount > charge.remainingPiasters) {
        errors[charge.id] = 'أكبر من الباقي.';
      } else if (amount > 0) {
        allocations.push({ chargeId: charge.id, amountPiasters: amount });
      }
    }
    this.lineErrors.set(errors);
    if (Object.keys(errors).length > 0) {
      this.formError.set('راجع المبالغ المكتوبة.');
      return;
    }
    if (allocations.length === 0) {
      this.formError.set('اكتب المبلغ المدفوع.');
      return;
    }

    this.saving.set(true);
    this.formError.set(null);
    this.api
      .pay({
        studentId: balance.studentId,
        paidOn: this.paidOn() || null,
        notes: this.notes().trim() || null,
        allocations,
        method: this.method(),
        // Cash has no reference, even one typed before switching back to cash.
        reference: this.method() === 1 ? null : this.reference().trim() || null,
      })
      .subscribe({
        next: (payment) => void this.router.navigate(['/payments', payment.id]),
        error: (error: unknown) => {
          this.saving.set(false);
          this.formError.set(failureText(error));
          // Someone else may have paid meanwhile: show the current amounts.
          this.reload(balance.studentId);
        },
      });
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected month(value: string): string {
    return formatMonth(value);
  }

  private load(studentId: number): void {
    this.studentId.set(studentId);
    this.error.set(null);
    this.api.balance(studentId).subscribe({
      next: (balance) => this.balance.set(balance),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  private reload(studentId: number): void {
    this.api.balance(studentId).subscribe({
      next: (balance) => this.balance.set(balance),
      error: () => undefined,
    });
  }
}
