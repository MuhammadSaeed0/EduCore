import { CardLabelsDirective } from '../../shared/card-labels';
import { MonthPicker } from '../../shared/month-picker';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ExportButtonComponent } from '../../shared/export-button';
import {
  GroupPayRuleItem,
  PayKind,
  PayRule,
  PayrollApi,
  PayrollStatement,
  Payout,
  TeacherStatement,
  describeRule,
  formatPercent,
  payKindNames,
} from '../../core/api/payroll.api';
import { Clock } from '../../shared/clock';
import { FieldErrors, errorMessage, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import {
  formatDate,
  formatMoney,
  formatMonth,
  moneyInput,
  nextMonth,
  parseMoney,
  countOf,
} from '../../shared/format';
import { DateInput } from '../../shared/date-input';

export const payoutNotesMaxLength = 500;
export const payoutVoidReasonMaxLength = 200;

/**
 * Teacher pay for a month (managers): what each teacher earned by their groups' rules, what was
 * paid and what is left; recording and voiding payouts; and the rule of each group.
 */
@Component({
  selector: 'app-payroll-page',
  imports: [
    ExportButtonComponent,
    DateInput,
    CardLabelsDirective,
    MonthPicker,
    FieldErrorsComponent,
  ],
  template: `
    <div class="page-header">
      <h1>مرتبات المدرسين</h1>
      <app-export-button
        url="/api/payroll/export"
        fileName="payroll.csv"
        [params]="{ month: month() }"
      />
    </div>

    <div class="toolbar">
      <label>
        الشهر
        <app-month-picker [value]="month()" [max]="maxMonth" (valueChange)="setMonth($event)" />
      </label>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (statement(); as s) {
      <section class="card" aria-labelledby="statement-title">
        <h2 id="statement-title">كشف الشهر</h2>
        <table appCardLabels class="data statement">
          <thead>
            <tr>
              <th scope="col">المدرس والمجموعة</th>
              <th scope="col">الحساب</th>
              <th scope="col">المستحق</th>
              <th scope="col">المصروف</th>
              <th scope="col">الباقي</th>
              <th scope="col"><span class="visually-hidden">إجراءات</span></th>
            </tr>
          </thead>
          <tbody>
            @for (t of s.teachers; track t.teacherId) {
              <tr class="teacher" [attr.data-teacher]="t.teacherId">
                <th scope="row">{{ t.teacherName }}</th>
                <td></td>
                <td>{{ money(t.duePiasters) }}</td>
                <td>{{ money(t.paidPiasters) }}</td>
                <td [class.loss]="t.remainingPiasters < 0">{{ money(t.remainingPiasters) }}</td>
                <td class="row-actions">
                  <button type="button" class="secondary" (click)="startPay(t)">صرف</button>
                </td>
              </tr>
              @for (l of t.lines; track l.groupId) {
                <tr class="line" [attr.data-group]="l.groupId">
                  <td>{{ l.groupName }}</td>
                  <td>{{ basis(l.rule, l.collectedPiasters, l.sessions) }}</td>
                  <td>{{ money(l.duePiasters) }}</td>
                  <td colspan="3"></td>
                </tr>
              }
            } @empty {
              <tr>
                <td colspan="6">لا يوجد مستحقات ولا مبالغ مصروفة في هذا الشهر.</td>
              </tr>
            }
          </tbody>
          @if (s.teachers.length) {
            <tfoot>
              <tr>
                <th scope="row">الإجمالي</th>
                <td></td>
                <td>{{ money(s.duePiasters) }}</td>
                <td>{{ money(s.paidPiasters) }}</td>
                <td>{{ money(s.remainingPiasters) }}</td>
                <td></td>
              </tr>
            </tfoot>
          }
        </table>
        @if (s.groupsWithoutRule.length) {
          <p class="status warning unruled" role="note">
            مجموعات عليها حصص أو اشتراكات هذا الشهر بدون قاعدة حساب، فلا يظهر لها مستحق:
            {{ unruledNames(s) }}. حدد القاعدة من الجدول بالأسفل.
          </p>
        }
        <p class="muted">
          النسبة تُحسب من المحصل لاشتراكات الشهر في أي وقت دُفع، فقد يزيد المستحق مع تحصيل المتأخرات.
          المبالغ المصروفة تُحفظ كما دُفعت.
        </p>
      </section>
    }

    @if (paying(); as t) {
      <section class="card" aria-labelledby="pay-title">
        <h2 id="pay-title">صرف لـ{{ t.teacherName }} عن {{ monthLabel() }}</h2>
        <form class="form-grid" (submit)="$event.preventDefault(); pay(t)">
          <div class="field">
            <label for="pay-amount">المبلغ بالجنيه</label>
            <input
              id="pay-amount"
              class="amount"
              inputmode="decimal"
              [value]="payAmount()"
              (input)="payAmount.set($any($event.target).value)"
            />
            <app-field-errors [errors]="payErrors()" field="amountPiasters" />
          </div>
          <div class="field">
            <label for="pay-date">تاريخ الصرف</label>
            <app-date-input
              inputId="pay-date"
              [max]="today"
              [value]="payDate()"
              (valueChange)="payDate.set($event)"
            />
            <app-field-errors [errors]="payErrors()" field="paidOn" />
          </div>
          <div class="field wide">
            <label for="pay-notes">ملاحظات</label>
            <input
              id="pay-notes"
              [maxLength]="notesMaxLength"
              [value]="payNotes()"
              (input)="payNotes.set($any($event.target).value)"
            />
            <app-field-errors [errors]="payErrors()" field="notes" />
          </div>
          @if (payError(); as message) {
            <p class="status error" role="alert">{{ message }}</p>
          }
          <div class="actions">
            <button type="submit" [disabled]="busy()">تسجيل الصرف</button>
            <button type="button" class="secondary" (click)="paying.set(null)">رجوع</button>
          </div>
        </form>
      </section>
    }

    <section class="card" aria-labelledby="payouts-title">
      <h2 id="payouts-title">المبالغ المصروفة عن الشهر</h2>
      <table appCardLabels class="data payouts">
        <thead>
          <tr>
            <th scope="col">رقم</th>
            <th scope="col">المدرس</th>
            <th scope="col">تاريخ الصرف</th>
            <th scope="col">المبلغ</th>
            <th scope="col">سجله</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (p of payouts(); track p.id) {
            <tr [class.archived]="p.isVoided" [attr.data-number]="p.number">
              <td dir="ltr">{{ p.number }}</td>
              <td>
                {{ p.teacherName }}
                @if (p.notes) {
                  <span class="muted cell-note">{{ p.notes }}</span>
                }
                @if (p.isVoided) {
                  <span class="muted cell-note"
                    ><span class="badge">ملغي</span>ألغاه {{ p.voidedByName }}. السبب:
                    {{ p.voidReason }}</span
                  >
                }
              </td>
              <td dir="ltr">{{ date(p.paidOn) }}</td>
              <td>{{ money(p.amountPiasters) }}</td>
              <td>{{ p.recordedByName }}</td>
              <td class="row-actions">
                @if (!p.isVoided) {
                  <button type="button" class="secondary" (click)="startVoid(p)">إلغاء</button>
                }
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="6">لم يُصرف شيء عن هذا الشهر.</td>
            </tr>
          }
        </tbody>
      </table>

      @if (voiding(); as v) {
        <div class="void-payout">
          <h3 id="void-payout-title">إلغاء الصرف رقم {{ v.number }}</h3>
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
            <button type="button" class="danger" [disabled]="busy()" (click)="confirmVoid(v)">
              تأكيد الإلغاء
            </button>
            <button type="button" class="secondary" (click)="voiding.set(null)">رجوع</button>
          </div>
        </div>
      }
    </section>

    <section class="card" aria-labelledby="rules-title">
      <h2 id="rules-title">طريقة حساب كل مجموعة في {{ monthLabel() }}</h2>
      <p class="muted">
        التعديل يسري من الشهر المختار وما بعده، والشهور السابقة تحتفظ بطريقة حسابها. في الشهر الحالي
        يمكن أن يبدأ التعديل من الشهر القادم.
      </p>
      <table appCardLabels class="data rules">
        <thead>
          <tr>
            <th scope="col">المجموعة</th>
            <th scope="col">المدرس</th>
            <th scope="col">القاعدة</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (r of rules(); track r.groupId) {
            @if (editing() === r.groupId) {
              <tr class="inline-edit" [attr.data-group]="r.groupId">
                <td>{{ r.groupName }}</td>
                <td>{{ r.teacherName }}</td>
                <td>
                  <select
                    id="rule-kind"
                    aria-label="طريقة الحساب"
                    (change)="ruleKind.set($any($event.target).value)"
                  >
                    <!-- [selected] per option: a [value] on the select is set before its options exist. -->
                    <option value="" [selected]="!ruleKind()">بدون قاعدة</option>
                    @for (k of kinds; track k) {
                      <option [value]="k" [selected]="ruleKind() === '' + k">
                        {{ kindNames[k] }}
                      </option>
                    }
                  </select>
                  @if (ruleKind()) {
                    <input
                      id="rule-value"
                      class="amount"
                      inputmode="decimal"
                      [attr.aria-label]="ruleKind() === '1' ? 'النسبة %' : 'المبلغ بالجنيه'"
                      [value]="ruleValue()"
                      (input)="ruleValue.set($any($event.target).value)"
                    />
                    {{ ruleKind() === '1' ? '%' : 'ج.م' }}
                  }
                  <app-field-errors [errors]="ruleErrors()" field="kind" />
                  <app-field-errors [errors]="ruleErrors()" field="percentBasisPoints" />
                  <app-field-errors [errors]="ruleErrors()" field="amountPiasters" />
                  @if (fromChoices().length > 1) {
                    <label class="rule-from">
                      يبدأ من
                      <select id="rule-from" (change)="ruleFrom.set($any($event.target).value)">
                        @for (m of fromChoices(); track m) {
                          <option [value]="m" [selected]="m === ruleFrom()">
                            {{ monthName(m + '-01') }}
                          </option>
                        }
                      </select>
                    </label>
                  }
                  <app-field-errors [errors]="ruleErrors()" field="from" />
                  @if (ruleError(); as message) {
                    <p class="field-error" role="alert">{{ message }}</p>
                  }
                </td>
                <td class="row-actions">
                  <button type="button" [disabled]="busy()" (click)="saveRule(r)">حفظ</button>
                  <button type="button" class="secondary" (click)="editing.set(null)">رجوع</button>
                </td>
              </tr>
            } @else {
              <tr [attr.data-group]="r.groupId" [class.archived]="!r.isActive">
                <td>{{ r.groupName }}</td>
                <td>{{ r.teacherName }}</td>
                <td>
                  {{ ruleText(r.rule) }}
                  @if (r.from) {
                    <span class="muted since">من {{ monthName(r.from) }}</span>
                  }
                  @if (r.nextChange) {
                    &ngsp;<span class="muted next-change"
                      >تتغير من {{ monthName(r.nextChange) }}</span
                    >
                  }
                </td>
                <td class="row-actions">
                  <button type="button" class="secondary" (click)="edit(r)">تعديل</button>
                  @if (canCancel(r)) {
                    <button
                      type="button"
                      class="secondary"
                      [disabled]="busy()"
                      (click)="cancelChange(r)"
                    >
                      إلغاء التغيير
                    </button>
                  }
                </td>
              </tr>
            }
          } @empty {
            <tr>
              <td colspan="4">لا توجد مجموعات.</td>
            </tr>
          }
        </tbody>
      </table>
    </section>
  `,
})
export class PayrollPage implements OnInit {
  private readonly api = inject(PayrollApi);
  protected readonly today = inject(Clock).today();

  protected readonly kinds: PayKind[] = [1, 2, 3];
  protected readonly kindNames = payKindNames;
  protected readonly notesMaxLength = payoutNotesMaxLength;
  protected readonly reasonMaxLength = payoutVoidReasonMaxLength;
  protected readonly maxMonth = this.today.slice(0, 7);

  protected readonly month = signal(this.today.slice(0, 7));
  protected readonly statement = signal<PayrollStatement | null>(null);
  protected readonly payouts = signal<Payout[]>([]);
  protected readonly rules = signal<GroupPayRuleItem[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);

  protected readonly paying = signal<TeacherStatement | null>(null);
  protected readonly payAmount = signal('');
  protected readonly payDate = signal(this.today);
  protected readonly payNotes = signal('');
  protected readonly payErrors = signal<FieldErrors>({});
  protected readonly payError = signal<string | null>(null);

  protected readonly voiding = signal<Payout | null>(null);
  protected readonly reason = signal('');
  protected readonly voidError = signal<string | null>(null);

  protected readonly editing = signal<number | null>(null);
  protected readonly ruleKind = signal('');
  protected readonly ruleValue = signal('');
  protected readonly ruleFrom = signal('');
  protected readonly ruleErrors = signal<FieldErrors>({});
  protected readonly ruleError = signal<string | null>(null);

  ngOnInit(): void {
    this.loadMonth();
    this.loadRules();
  }

  protected setMonth(value: string): void {
    if (/^\d{4}-\d{2}$/.test(value)) {
      this.month.set(value);
      this.paying.set(null);
      this.voiding.set(null);
      this.editing.set(null);
      this.loadMonth();
      this.loadRules();
    }
  }

  /** Months a rule edit can start from: the month shown, and next month when this month is shown. */
  protected fromChoices(): string[] {
    const month = this.month();
    return month === this.maxMonth ? [month, nextMonth(month)] : [month];
  }

  protected monthLabel(): string {
    const s = this.statement();
    return s ? formatMonth(s.month) : this.month();
  }

  protected startPay(teacher: TeacherStatement): void {
    this.paying.set(teacher);
    this.payAmount.set(teacher.remainingPiasters > 0 ? moneyInput(teacher.remainingPiasters) : '');
    this.payDate.set(this.today);
    this.payNotes.set('');
    this.payErrors.set({});
    this.payError.set(null);
  }

  protected pay(teacher: TeacherStatement): void {
    if (this.busy()) {
      return;
    }
    const amountPiasters = parseMoney(this.payAmount());
    if (amountPiasters === null || amountPiasters <= 0) {
      this.payErrors.set({ amountPiasters: ['invalid_amount'] });
      return;
    }
    this.payErrors.set({});
    this.payError.set(null);
    this.busy.set(true);
    this.api
      .pay({
        teacherId: teacher.teacherId,
        month: `${this.month()}-01`,
        amountPiasters,
        paidOn: this.payDate() || null,
        notes: this.payNotes().trim() || null,
      })
      .subscribe({
        next: () => {
          this.busy.set(false);
          this.paying.set(null);
          this.loadMonth();
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          this.payErrors.set(failure.fields);
          this.payError.set(failure.general);
        },
      });
  }

  protected startVoid(payout: Payout): void {
    this.voiding.set(payout);
    this.reason.set('');
    this.voidError.set(null);
  }

  protected confirmVoid(payout: Payout): void {
    const reason = this.reason().trim();
    if (!reason) {
      this.voidError.set('اكتب سبب الإلغاء.');
      return;
    }
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.voidError.set(null);
    this.api.void(payout.id, reason).subscribe({
      next: () => {
        this.busy.set(false);
        this.voiding.set(null);
        this.loadMonth();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        const codes = Object.values(failure.fields).flat();
        this.voidError.set(failure.general ?? codes.map(errorMessage).join(' '));
      },
    });
  }

  protected edit(item: GroupPayRuleItem): void {
    this.editing.set(item.groupId);
    this.ruleFrom.set(this.month());
    this.ruleErrors.set({});
    this.ruleError.set(null);
    const rule = item.rule;
    this.ruleKind.set(rule ? String(rule.kind) : '');
    this.ruleValue.set(
      !rule
        ? ''
        : rule.kind === 1
          ? moneyInput(rule.percentBasisPoints ?? 0)
          : moneyInput(rule.amountPiasters ?? 0),
    );
  }

  protected saveRule(item: GroupPayRuleItem): void {
    if (this.busy()) {
      return;
    }
    const kind = this.ruleKind() ? (Number(this.ruleKind()) as PayKind) : null;
    // Percentages are typed like amounts ("70", "33.33") and sent in hundredths.
    const value = kind ? parseMoney(this.ruleValue()) : null;
    if (kind && value === null) {
      this.ruleErrors.set({
        [kind === 1 ? 'percentBasisPoints' : 'amountPiasters']: ['invalid_amount'],
      });
      return;
    }
    this.ruleErrors.set({});
    this.ruleError.set(null);
    this.busy.set(true);
    const from = this.ruleFrom() || this.month();
    this.api
      .setRule(item.groupId, {
        kind,
        percentBasisPoints: kind === 1 ? value : null,
        amountPiasters: kind && kind !== 1 ? value : null,
        from: `${from}-01`,
      })
      .subscribe({
        next: (saved) => {
          this.busy.set(false);
          this.editing.set(null);
          if (from === this.month()) {
            this.rules.update((rules) =>
              rules.map((r) => (r.groupId === saved.groupId ? saved : r)),
            );
          } else {
            // A change set ahead: the month shown keeps its rule and now lists the coming change.
            this.loadRules();
          }
          this.loadMonth();
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          this.ruleErrors.set(failure.fields);
          this.ruleError.set(failure.general);
        },
      });
  }

  /** Only a change in a month still to come can be cancelled; earlier ones are history. */
  protected canCancel(item: GroupPayRuleItem): boolean {
    return !!item.nextChange && item.nextChange.slice(0, 7) > this.maxMonth;
  }

  protected cancelChange(item: GroupPayRuleItem): void {
    if (this.busy() || !item.nextChange) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.api.cancelChange(item.groupId, item.nextChange.slice(0, 7)).subscribe({
      next: () => {
        this.busy.set(false);
        this.loadRules();
        this.loadMonth();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        this.error.set(
          failure.general ?? Object.values(failure.fields).flat().map(errorMessage).join(' '),
        );
      },
    });
  }

  protected ruleText(rule: PayRule | null): string {
    return describeRule(rule);
  }

  protected basis(rule: PayRule, collected: number, sessions: number): string {
    switch (rule.kind) {
      case 1:
        return `${formatPercent(rule.percentBasisPoints ?? 0)} من ${formatMoney(collected)}`;
      case 2:
        return `${countOf(sessions, 'sessions')} × ${formatMoney(rule.amountPiasters ?? 0)}`;
      default:
        return 'مبلغ شهري ثابت';
    }
  }

  protected monthName(value: string): string {
    return formatMonth(value);
  }

  protected unruledNames(s: PayrollStatement): string {
    return s.groupsWithoutRule.map((g) => `${g.groupName} (${g.teacherName})`).join('، ');
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  private loadMonth(): void {
    this.error.set(null);
    const month = this.month();
    this.api.statement(month).subscribe({
      next: (statement) => this.statement.set(statement),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
    this.api.payouts(month).subscribe({
      next: (page) => this.payouts.set(page.items),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  private loadRules(): void {
    const month = this.month();
    this.api.rules(month).subscribe({
      // A slower answer for a month no longer shown is dropped.
      next: (rules) => {
        if (month === this.month()) {
          this.rules.set(rules);
        }
      },
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }
}
