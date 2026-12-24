import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { ExportButtonComponent } from '../../shared/export-button';
import { RouterLink } from '@angular/router';
import {
  Expense,
  ExpenseCategory,
  ExpensePage,
  ExpensesApi,
  expenseCategories,
  expenseCategoryNames,
} from '../../core/api/expenses.api';
import { Clock } from '../../shared/clock';
import { FieldErrors, errorMessage, readApiFailure } from '../../shared/errors';
import { FieldErrorsComponent } from '../../shared/field-errors';
import { ListStart } from '../../shared/list-start';
import { countOf, formatDate, formatMoney, parseMoney } from '../../shared/format';
import { DateInput } from '../../shared/date-input';

export const expenseDescriptionMaxLength = 200;
export const expenseVoidReasonMaxLength = 200;
const pageSize = 50;

/**
 * The centre's expenses (managers): record one, list them by period and category, and void a
 * mistake with a reason. Voided expenses stay listed and stop counting.
 */
@Component({
  selector: 'app-expenses-page',
  imports: [
    ExportButtonComponent,
    CardLabelsDirective,
    ListStart,
    DateInput,
    RouterLink,
    FieldErrorsComponent,
  ],
  template: `
    <div class="page-header">
      <h1>المصروفات</h1>
      <div class="actions">
        <app-export-button
          url="/api/expenses/export"
          fileName="expenses.csv"
          [params]="exportParams()"
        />
        <a class="button secondary" routerLink="/reports/profit">صافي الربح الشهري</a>
      </div>
    </div>

    <section class="card" aria-labelledby="new-expense-title">
      <h2 id="new-expense-title">تسجيل مصروف</h2>
      <form class="form-grid" (submit)="$event.preventDefault(); add()">
        <div class="field">
          <label for="expense-category">البند</label>
          <select
            id="expense-category"
            [value]="category()"
            (change)="setFormCategory($any($event.target).value)"
          >
            @for (c of categories; track c) {
              <option [value]="c">{{ categoryNames[c] }}</option>
            }
          </select>
          <app-field-errors [errors]="errors()" field="category" />
        </div>
        <div class="field">
          <label for="expense-amount">المبلغ بالجنيه</label>
          <input
            id="expense-amount"
            class="amount"
            inputmode="decimal"
            [value]="amount()"
            (input)="amount.set($any($event.target).value)"
          />
          <app-field-errors [errors]="errors()" field="amountPiasters" />
        </div>
        <div class="field">
          <label for="expense-date">التاريخ</label>
          <app-date-input
            inputId="expense-date"
            [max]="today"
            [value]="spentOn()"
            (valueChange)="spentOn.set($event)"
          />
          <app-field-errors [errors]="errors()" field="spentOn" />
        </div>
        <div class="field">
          <label for="expense-description">البيان</label>
          <input
            id="expense-description"
            [maxLength]="descriptionMaxLength"
            [value]="description()"
            (input)="description.set($any($event.target).value)"
            placeholder="مثال: إيجار شهر سبتمبر"
          />
          <app-field-errors [errors]="errors()" field="description" />
        </div>
        @if (formError(); as message) {
          <p class="status error" role="alert">{{ message }}</p>
        }
        @if (added(); as e) {
          <p class="status success" role="status">تم تسجيل المصروف رقم {{ e.number }}.</p>
        }
        <div class="actions">
          <button type="submit" [disabled]="busy()">تسجيل المصروف</button>
        </div>
      </form>
    </section>

    <div class="toolbar">
      <label>
        من
        <app-date-input [value]="query().from" [max]="today" (valueChange)="set('from', $event)" />
      </label>
      <label>
        إلى
        <app-date-input [value]="query().to" [max]="today" (valueChange)="set('to', $event)" />
      </label>
      <label>
        البند
        <select id="filter-category" (change)="setCategory($any($event.target).value)">
          <option value="">كل البنود</option>
          @for (c of categories; track c) {
            <option [value]="c">{{ categoryNames[c] }}</option>
          }
        </select>
      </label>
      <label class="toggle">
        <input type="checkbox" [checked]="query().includeVoided" (change)="toggleVoided()" />
        عرض المصروفات الملغاة
      </label>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (page(); as p) {
      <p class="total">إجمالي المصروفات في هذه الفترة: {{ money(p.amountPiasters) }}</p>
    }

    <table appCardLabels appListStart class="data">
      <thead>
        <tr>
          <th scope="col">رقم</th>
          <th scope="col">التاريخ</th>
          <th scope="col">البند</th>
          <th scope="col">البيان</th>
          <th scope="col">المبلغ</th>
          <th scope="col">سجله</th>
          <th scope="col"><span class="visually-hidden">إجراءات</span></th>
        </tr>
      </thead>
      <tbody>
        @for (e of page()?.items ?? []; track e.id) {
          <tr [class.archived]="e.isVoided" [attr.data-number]="e.number">
            <td dir="ltr">{{ e.number }}</td>
            <td dir="ltr">{{ date(e.spentOn) }}</td>
            <td>{{ categoryNames[e.category] }}</td>
            <td>
              {{ e.description }}
              @if (e.isVoided) {
                <span class="muted cell-note"
                  ><span class="badge">ملغي</span>ألغاه {{ e.voidedByName }}. السبب:
                  {{ e.voidReason }}</span
                >
              }
            </td>
            <td>{{ money(e.amountPiasters) }}</td>
            <td>{{ e.recordedByName }}</td>
            <td class="row-actions">
              @if (!e.isVoided) {
                <button type="button" class="secondary" (click)="startVoid(e)">إلغاء</button>
              }
            </td>
          </tr>
        } @empty {
          <tr>
            <td colspan="7">
              {{ page() === null ? 'جاري التحميل…' : 'لا توجد مصروفات في هذه الفترة.' }}
            </td>
          </tr>
        }
      </tbody>
    </table>

    @if (page(); as p) {
      <nav class="pager" aria-label="صفحات المصروفات">
        <button type="button" class="secondary" [disabled]="p.page <= 1" (click)="goTo(p.page - 1)">
          السابق
        </button>
        <span>صفحة {{ p.page }} من {{ pageCount() }} · {{ count(p.total, 'expenses') }}</span>
        <button
          type="button"
          class="secondary"
          [disabled]="p.page >= pageCount()"
          (click)="goTo(p.page + 1)"
        >
          التالي
        </button>
      </nav>
    }

    @if (voiding(); as v) {
      <section class="card" aria-labelledby="void-expense-title">
        <h2 id="void-expense-title">إلغاء المصروف رقم {{ v.number }}</h2>
        <p class="muted">
          {{ v.description }}، {{ money(v.amountPiasters) }}. يبقى في السجل مع علامة "ملغي" ولا يدخل
          في الحساب.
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
          <button type="button" class="danger" [disabled]="busy()" (click)="confirmVoid(v)">
            تأكيد الإلغاء
          </button>
          <button type="button" class="secondary" (click)="voiding.set(null)">رجوع</button>
        </div>
      </section>
    }
  `,
})
export class ExpensesPage implements OnInit {
  private readonly api = inject(ExpensesApi);
  protected readonly today = inject(Clock).today();

  protected readonly categories = expenseCategories;
  protected readonly categoryNames = expenseCategoryNames;
  protected readonly descriptionMaxLength = expenseDescriptionMaxLength;
  protected readonly reasonMaxLength = expenseVoidReasonMaxLength;

  protected readonly category = signal<ExpenseCategory>(1);
  protected readonly amount = signal('');
  protected readonly spentOn = signal(this.today);
  protected readonly description = signal('');
  protected readonly errors = signal<FieldErrors>({});
  protected readonly formError = signal<string | null>(null);
  protected readonly added = signal<Expense | null>(null);
  protected readonly busy = signal(false);

  protected readonly query = signal<{
    from: string;
    to: string;
    category: ExpenseCategory | null;
    includeVoided: boolean;
    page: number;
  }>({
    from: `${this.today.slice(0, 7)}-01`,
    to: this.today,
    category: null,
    includeVoided: true,
    page: 1,
  });
  protected readonly page = signal<ExpensePage | null>(null);
  /** The filters the list shows now, for the export (every page, not this one). */
  protected readonly exportParams = computed(() => {
    const q = this.query();
    return {
      from: q.from || null,
      to: q.to || null,
      category: q.category,
      includeVoided: q.includeVoided ? null : false,
    };
  });
  protected readonly error = signal<string | null>(null);
  protected readonly count = countOf;
  protected readonly pageCount = computed(() => {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1;
  });

  protected readonly voiding = signal<Expense | null>(null);
  protected readonly reason = signal('');
  protected readonly voidError = signal<string | null>(null);

  private readonly listStart = viewChild.required(ListStart);
  private request: { unsubscribe(): void } | null = null;

  ngOnInit(): void {
    this.load();
  }

  protected add(): void {
    if (this.busy()) {
      return;
    }
    this.added.set(null);
    this.formError.set(null);
    const amountPiasters = parseMoney(this.amount());
    if (amountPiasters === null || amountPiasters <= 0) {
      this.errors.set({ amountPiasters: ['invalid_amount'] });
      return;
    }
    this.errors.set({});
    this.busy.set(true);
    this.api
      .create({
        category: this.category(),
        amountPiasters,
        spentOn: this.spentOn() || null,
        description: this.description().trim(),
      })
      .subscribe({
        next: (expense) => {
          this.busy.set(false);
          this.added.set(expense);
          this.amount.set('');
          this.description.set('');
          this.load();
        },
        error: (error: unknown) => {
          this.busy.set(false);
          const failure = readApiFailure(error);
          this.errors.set(failure.fields);
          this.formError.set(failure.general);
        },
      });
  }

  protected setFormCategory(value: string): void {
    this.category.set(Number(value) as ExpenseCategory);
  }

  protected startVoid(expense: Expense): void {
    this.voiding.set(expense);
    this.reason.set('');
    this.voidError.set(null);
  }

  protected confirmVoid(expense: Expense): void {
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
    this.api.void(expense.id, reason).subscribe({
      next: () => {
        this.busy.set(false);
        this.voiding.set(null);
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        const failure = readApiFailure(error);
        const codes = Object.values(failure.fields).flat();
        this.voidError.set(failure.general ?? codes.map(errorMessage).join(' '));
      },
    });
  }

  protected set(key: 'from' | 'to', value: string): void {
    this.query.update((q) => ({ ...q, [key]: value, page: 1 }));
    this.load();
  }

  protected setCategory(value: string): void {
    this.query.update((q) => ({
      ...q,
      category: value ? (Number(value) as ExpenseCategory) : null,
      page: 1,
    }));
    this.load();
  }

  protected toggleVoided(): void {
    this.query.update((q) => ({ ...q, includeVoided: !q.includeVoided, page: 1 }));
    this.load();
  }

  protected goTo(page: number): void {
    this.query.update((q) => ({ ...q, page }));
    this.load(true);
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected date(value: string): string {
    return formatDate(value);
  }

  private load(turned = false): void {
    const q = this.query();
    this.request?.unsubscribe();
    this.error.set(null);
    this.request = this.api
      .list({
        from: q.from || null,
        to: q.to || null,
        category: q.category,
        includeVoided: q.includeVoided,
        page: q.page > 1 ? q.page : undefined,
        pageSize,
      })
      .subscribe({
        next: (page) => {
          this.page.set(page);
          if (turned) {
            this.listStart().show();
          }
        },
        error: (error: unknown) => this.error.set(readApiFailure(error).general),
      });
  }
}
