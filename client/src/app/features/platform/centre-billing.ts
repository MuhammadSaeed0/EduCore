import { Component, OnInit, WritableSignal, inject, input, signal } from '@angular/core';
import {
  CentreBilling,
  CentrePlatformPayment,
  PaymentMethod,
  PlatformPlan,
  SubscriptionPeriod,
} from '../../core/api/models';
import { PlatformApi } from '../../core/api/platform.api';
import { CardLabelsDirective } from '../../shared/card-labels';
import { Clock } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { DateInput } from '../../shared/date-input';
import { FieldErrors, failureText, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import {
  formatDate,
  formatMoney,
  moneyInput,
  parseMoney,
  paymentMethodNames,
  paymentMethods,
  planName,
} from '../../shared/format';
import { daysLeftText, owedText, subscriptionBadges } from './billing.page';

/** "yyyy-MM-dd" moved by whole days. */
export function addDays(day: string, days: number): string {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

/** The last day of a month-long period starting on `day` (the 5th → the 4th of next month). */
export function monthEnd(day: string): string {
  const [y, m, d] = day.split('-').map(Number);
  const next = new Date(Date.UTC(y, m, 1));
  const lastOfNext = new Date(Date.UTC(y, m + 1, 0)).getUTCDate();
  next.setUTCDate(Math.min(d, lastOfNext));
  return addDays(next.toISOString().slice(0, 10), -1);
}

interface PeriodForm {
  planId: number | null;
  price: string;
  startsOn: string;
  endsOn: string;
  notes: string;
}

interface PaymentForm {
  amount: string;
  paidOn: string;
  method: PaymentMethod;
  reference: string;
  notes: string;
}

/**
 * The centre page's subscription tab (platform site): where the centre stands, its periods and
 * what it has paid, with forms to add, change or remove them. Every change goes in the centre's
 * platform trail; nothing here suspends a centre.
 */
@Component({
  selector: 'app-centre-billing',
  imports: [CardLabelsDirective, DateInput, FieldErrorsComponent],
  template: `
    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (billing(); as b) {
      <section class="card centre-billing-summary" aria-labelledby="billing-summary-title">
        <h2 id="billing-summary-title">
          الاشتراك
          @if (badges[b.summary.state]; as badge) {
            <span
              class="pill state-badge"
              [class.warning]="badge.tone === 'warning'"
              [class.negative]="badge.tone === 'negative'"
              >{{ badge.text }}</span
            >
          }
        </h2>
        <dl class="details">
          <dt>خطة الفترة</dt>
          <dd>{{ plan(b.summary.periodPlanCode ?? b.summary.planCode) }}</dd>
          <dt>مغطى حتى</dt>
          <dd class="covered">
            @if (b.summary.coveredUntil) {
              {{ date(b.summary.coveredUntil) }} · {{ daysLeft(b) }}
            } @else {
              —
            }
          </dd>
          <dt>المستحق</dt>
          <dd class="owed" [class.loss]="b.summary.owedPiasters > 0">
            {{ owed(b.summary.owedPiasters) }}
          </dd>
          <dt>آخر دفعة</dt>
          <dd class="last-payment">
            @if (b.summary.lastPaymentOn) {
              {{ date(b.summary.lastPaymentOn) }} · {{ money(b.summary.lastPaymentPiasters ?? 0) }}
            } @else {
              لا يوجد
            }
          </dd>
        </dl>
        <p class="muted">لا يتم إيقاف أي سنتر تلقائيًا عند انتهاء اشتراكه.</p>
      </section>

      <section class="card" aria-labelledby="periods-title">
        <h2 id="periods-title">فترات الاشتراك</h2>
        <table appCardLabels class="data compact periods">
          <thead>
            <tr>
              <th scope="col">من</th>
              <th scope="col">إلى</th>
              <th scope="col">الخطة</th>
              <th scope="col">السعر</th>
              <th scope="col">ملاحظات</th>
              @if (!readOnly()) {
                <th scope="col"><span class="visually-hidden">إجراءات</span></th>
              }
            </tr>
          </thead>
          <tbody>
            @for (p of b.periods; track p.id) {
              <tr [attr.data-period]="p.id" [class.editing]="editing() === p.id">
                <td class="phone-head">{{ date(p.startsOn) }}</td>
                <td class="phone-head">{{ date(p.endsOn) }}</td>
                <td class="phone-meta">{{ plan(p.planCode) }}</td>
                <td class="phone-key">{{ money(p.pricePiasters) }}</td>
                <td class="phone-meta">{{ p.notes ?? '—' }}</td>
                @if (!readOnly()) {
                  <td class="row-actions">
                    <button type="button" class="link" (click)="edit(p)">تعديل</button>
                    <button type="button" class="link danger" (click)="removePeriod(p)">حذف</button>
                  </td>
                }
              </tr>
            } @empty {
              <tr class="empty">
                <td [attr.colspan]="readOnly() ? 5 : 6">لا توجد فترات اشتراك بعد.</td>
              </tr>
            }
          </tbody>
        </table>

        @if (!readOnly()) {
          <form class="period-form" (submit)="$event.preventDefault(); savePeriod()">
            <h3>{{ editing() === null ? 'فترة جديدة' : 'تعديل الفترة' }}</h3>
            <div class="form-grid">
              <label>
                الخطة
                <select id="period-plan" (change)="setPeriod('planId', +$any($event.target).value)">
                  @for (p of plans(); track p.id) {
                    <option [value]="p.id" [selected]="period().planId === p.id">
                      {{ plan(p.code) }}
                    </option>
                  }
                </select>
                <app-field-errors [errors]="periodErrors()" field="planId" />
              </label>
              <label>
                السعر بالجنيه
                <input
                  id="period-price"
                  inputmode="decimal"
                  [value]="period().price"
                  (input)="setPeriod('price', $any($event.target).value)"
                />
                <app-field-errors [errors]="periodErrors()" field="pricePiasters" />
              </label>
              <label for="period-start">
                من
                <app-date-input
                  inputId="period-start"
                  [value]="period().startsOn"
                  (valueChange)="setPeriod('startsOn', $event)"
                />
                <app-field-errors [errors]="periodErrors()" field="startsOn" />
              </label>
              <label for="period-end">
                إلى
                <app-date-input
                  inputId="period-end"
                  [value]="period().endsOn"
                  [min]="period().startsOn || null"
                  (valueChange)="setPeriod('endsOn', $event)"
                />
                <app-field-errors [errors]="periodErrors()" field="endsOn" />
              </label>
              <label class="wide">
                ملاحظات
                <input
                  id="period-notes"
                  [value]="period().notes"
                  maxlength="500"
                  (input)="setPeriod('notes', $any($event.target).value)"
                />
              </label>
            </div>
            <div class="actions">
              <button type="submit" [disabled]="busy()">
                {{ editing() === null ? 'إضافة الفترة' : 'حفظ التعديل' }}
              </button>
              @if (editing() !== null) {
                <button type="button" class="secondary" (click)="cancelEdit()">إلغاء</button>
              }
            </div>
          </form>
        }
      </section>

      <section class="card" aria-labelledby="centre-payments-title">
        <h2 id="centre-payments-title">المدفوعات من السنتر</h2>
        <table appCardLabels class="data compact centre-payments">
          <thead>
            <tr>
              <th scope="col">التاريخ</th>
              <th scope="col">المبلغ</th>
              <th scope="col">الطريقة</th>
              <th scope="col">المرجع</th>
              <th scope="col">سجّلها</th>
              @if (!readOnly()) {
                <th scope="col"><span class="visually-hidden">إجراءات</span></th>
              }
            </tr>
          </thead>
          <tbody>
            @for (p of b.payments; track p.id) {
              <tr [attr.data-payment]="p.id">
                <td class="phone-head">{{ date(p.paidOn) }}</td>
                <td class="phone-key">{{ money(p.amountPiasters) }}</td>
                <td class="phone-meta">{{ methodNames[p.method] }}</td>
                <td class="phone-meta" dir="auto">{{ p.reference ?? '—' }}</td>
                <td class="phone-meta">{{ p.recordedByName }}</td>
                @if (!readOnly()) {
                  <td class="row-actions">
                    <button type="button" class="link danger" (click)="removePayment(p)">
                      حذف
                    </button>
                  </td>
                }
              </tr>
            } @empty {
              <tr class="empty">
                <td [attr.colspan]="readOnly() ? 5 : 6">لم يدفع السنتر شيئًا بعد.</td>
              </tr>
            }
          </tbody>
        </table>

        @if (!readOnly()) {
          <form class="centre-payment-form" (submit)="$event.preventDefault(); savePayment()">
            <h3>تسجيل دفعة</h3>
            <div class="form-grid">
              <label>
                المبلغ بالجنيه
                <input
                  id="centre-payment-amount"
                  inputmode="decimal"
                  [value]="payment().amount"
                  (input)="setPayment('amount', $any($event.target).value)"
                />
                <app-field-errors [errors]="paymentErrors()" field="amountPiasters" />
              </label>
              <label for="centre-payment-date">
                التاريخ
                <app-date-input
                  inputId="centre-payment-date"
                  [value]="payment().paidOn"
                  [max]="today"
                  (valueChange)="setPayment('paidOn', $event)"
                />
                <app-field-errors [errors]="paymentErrors()" field="paidOn" />
              </label>
              <label>
                طريقة الدفع
                <select id="centre-payment-method" (change)="setMethod($any($event.target).value)">
                  @for (m of methods; track m) {
                    <option [value]="m" [selected]="payment().method === m">
                      {{ methodNames[m] }}
                    </option>
                  }
                </select>
              </label>
              @if (payment().method !== 1) {
                <label>
                  رقم العملية أو المرجع
                  <input
                    id="centre-payment-reference"
                    dir="auto"
                    maxlength="100"
                    [value]="payment().reference"
                    (input)="setPayment('reference', $any($event.target).value)"
                  />
                </label>
              }
              <label class="wide">
                ملاحظات
                <input
                  id="centre-payment-notes"
                  maxlength="500"
                  [value]="payment().notes"
                  (input)="setPayment('notes', $any($event.target).value)"
                />
              </label>
            </div>
            <div class="actions">
              <button type="submit" [disabled]="busy()">تسجيل الدفعة</button>
            </div>
          </form>
        }
      </section>
    } @else if (!error()) {
      <p class="muted">جاري التحميل…</p>
    }
  `,
})
export class CentreBillingComponent implements OnInit {
  readonly centreId = input.required<number>();
  /** A view-only platform account: the periods and payments show, without the forms or actions. */
  readonly readOnly = input(false);

  private readonly api = inject(PlatformApi);
  private readonly confirm = inject(ConfirmService);
  protected readonly today = inject(Clock).today();

  protected readonly billing = signal<CentreBilling | null>(null);
  protected readonly plans = signal<PlatformPlan[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly editing = signal<number | null>(null);
  protected readonly period = signal<PeriodForm>(this.newPeriod(null));
  protected readonly payment = signal<PaymentForm>(this.newPayment());
  protected readonly periodErrors = signal<FieldErrors>({});
  protected readonly paymentErrors = signal<FieldErrors>({});

  protected readonly badges = subscriptionBadges;
  protected readonly methodNames = paymentMethodNames;
  protected readonly methods = paymentMethods;

  ngOnInit(): void {
    this.api.plans().subscribe({
      next: (plans) => {
        this.plans.set(plans);
        if (this.period().planId === null) {
          this.period.update((form) => ({ ...form, planId: this.defaultPlan(this.billing()) }));
        }
      },
    });
    this.api.centreBilling(this.centreId()).subscribe({
      next: (billing) => this.loaded(billing),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected setPeriod<K extends keyof PeriodForm>(key: K, value: PeriodForm[K]): void {
    this.period.update((form) => {
      const next = { ...form, [key]: value };
      // A new start moves a month-long end along with it, while adding.
      if (key === 'startsOn' && this.editing() === null && value) {
        next.endsOn = monthEnd(value as string);
      }
      return next;
    });
  }

  protected setPayment<K extends keyof PaymentForm>(key: K, value: PaymentForm[K]): void {
    this.payment.update((form) => ({ ...form, [key]: value }));
  }

  protected setMethod(value: string): void {
    this.setPayment('method', Number(value) as PaymentMethod);
  }

  protected edit(p: SubscriptionPeriod): void {
    this.editing.set(p.id);
    this.periodErrors.set({});
    this.period.set({
      planId: p.planId,
      price: moneyInput(p.pricePiasters),
      startsOn: p.startsOn,
      endsOn: p.endsOn,
      notes: p.notes ?? '',
    });
  }

  protected cancelEdit(): void {
    this.editing.set(null);
    this.periodErrors.set({});
    this.period.set(this.newPeriod(this.billing()));
  }

  protected savePeriod(): void {
    const form = this.period();
    const price = parseMoney(form.price);
    if (price === null) {
      this.periodErrors.set({ pricePiasters: [form.price.trim() ? 'out_of_range' : 'required'] });
      return;
    }
    const input = {
      planId: form.planId,
      pricePiasters: price,
      startsOn: form.startsOn,
      endsOn: form.endsOn,
      notes: form.notes.trim() || null,
    };
    const id = this.centreId();
    const editing = this.editing();
    this.save(
      editing === null ? this.api.addPeriod(id, input) : this.api.updatePeriod(id, editing, input),
      this.periodErrors,
      () => this.editing.set(null),
    );
  }

  protected savePayment(): void {
    const form = this.payment();
    const amount = parseMoney(form.amount);
    if (amount === null || amount === 0) {
      this.paymentErrors.set({
        amountPiasters: [form.amount.trim() ? 'out_of_range' : 'required'],
      });
      return;
    }
    this.save(
      this.api.addCentrePayment(this.centreId(), {
        amountPiasters: amount,
        paidOn: form.paidOn,
        method: form.method,
        reference: form.method === 1 ? null : form.reference.trim() || null,
        notes: form.notes.trim() || null,
      }),
      this.paymentErrors,
      () => this.payment.set(this.newPayment()),
    );
  }

  protected async removePeriod(p: SubscriptionPeriod): Promise<void> {
    const ok = await this.confirm.ask(
      `حذف فترة الاشتراك من ${formatDate(p.startsOn)} إلى ${formatDate(p.endsOn)}؟`,
      'حذف الفترة',
    );
    if (ok) {
      this.save(this.api.removePeriod(this.centreId(), p.id), null, () => {
        if (this.editing() === p.id) {
          this.editing.set(null);
        }
      });
    }
  }

  protected async removePayment(p: CentrePlatformPayment): Promise<void> {
    const ok = await this.confirm.ask(
      `حذف دفعة ${formatMoney(p.amountPiasters)} بتاريخ ${formatDate(p.paidOn)}؟`,
      'حذف الدفعة',
    );
    if (ok) {
      this.save(this.api.removeCentrePayment(this.centreId(), p.id), null);
    }
  }

  protected daysLeft(b: CentreBilling): string {
    return daysLeftText(b.summary);
  }

  protected owed(piasters: number): string {
    return owedText(piasters);
  }

  protected plan(code: string): string {
    return planName(code);
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  private save(
    request: ReturnType<PlatformApi['centreBilling']>,
    errors: WritableSignal<FieldErrors> | null,
    done?: () => void,
  ): void {
    this.busy.set(true);
    this.error.set(null);
    errors?.set({});
    request.subscribe({
      next: (billing) => {
        this.busy.set(false);
        done?.();
        this.loaded(billing);
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        if (errors && Object.keys(failure.fields).length) {
          errors.set(failure.fields);
        } else {
          this.error.set(failure.general ?? failureText(error));
        }
      },
    });
  }

  /** Shows the centre's billing; a new period is offered from the day after the last one. */
  private loaded(billing: CentreBilling): void {
    this.billing.set(billing);
    if (this.editing() === null) {
      this.period.set(this.newPeriod(billing));
    }
  }

  private newPeriod(billing: CentreBilling | null): PeriodForm {
    const last = billing?.periods[0];
    const startsOn = last ? addDays(last.endsOn, 1) : this.today;
    return {
      planId: last?.planId ?? this.defaultPlan(billing),
      price: last ? moneyInput(last.pricePiasters) : '',
      startsOn,
      endsOn: monthEnd(startsOn),
      notes: '',
    };
  }

  /** The centre's own plan, once the plans are known. */
  private defaultPlan(billing: CentreBilling | null): number | null {
    const plans = this.plans();
    return plans.find((p) => p.code === billing?.summary.planCode)?.id ?? plans[0]?.id ?? null;
  }

  private newPayment(): PaymentForm {
    return { amount: '', paidOn: this.today, method: 1, reference: '', notes: '' };
  }
}
