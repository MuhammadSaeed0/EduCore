import { CardLabelsDirective } from '../../shared/card-labels';
import { MonthPicker } from '../../shared/month-picker';
import { Component, DestroyRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { ExportButtonComponent } from '../../shared/export-button';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Subject, debounceTime, distinctUntilChanged } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { BillingApi } from '../../core/api/billing.api';
import { GroupsApi } from '../../core/api/groups.api';
import { Charge, ChargePage, ChargeStatusFilter, Group } from '../../core/api/models';
import { Clock, nextMonth } from '../../shared/clock';
import { ConfirmService } from '../../shared/confirm';
import { failureText, readApiFailure } from '../../shared/errors';
import { ListStart } from '../../shared/list-start';
import { countOf, formatMoney, formatMonth, moneyInput, parseMoney } from '../../shared/format';

const pageSize = 100;
export const discountReasonMaxLength = 200;

interface DiscountEdit {
  chargeId: number;
  amount: string;
  reason: string;
  error: string | null;
}

function readStatus(value: string | null): ChargeStatusFilter {
  return value === '1' ? 1 : value === '2' ? 2 : 0;
}

/** A month's charges per student and group. Managers create the month's charges and set discounts. */
@Component({
  selector: 'app-charges-page',
  imports: [ExportButtonComponent, CardLabelsDirective, ListStart, MonthPicker, RouterLink],
  template: `
    <div class="page-header">
      <h1>الاشتراكات</h1>
      @if (auth.can(permission.financeReports) || auth.isManager()) {
        <div class="actions">
          @if (auth.can(permission.financeReports)) {
            <app-export-button
              url="/api/charges/export"
              fileName="charges.csv"
              [params]="exportParams()"
            />
          }
          @if (auth.isManager()) {
            <button type="button" (click)="generate()" [disabled]="busy() || !month()">
              إنشاء اشتراكات {{ month() ? monthName(month()) : 'الشهر' }}
            </button>
          }
        </div>
      }
    </div>

    <div class="toolbar">
      <label class="search">
        <span class="visually-hidden">بحث</span>
        <input
          id="charges-search"
          type="search"
          placeholder="دوّر بالاسم أو موبايل الطالب أو ولي الأمر"
          [value]="searchText()"
          (input)="onSearch($any($event.target).value)"
        />
      </label>
      <label>
        الشهر
        <app-month-picker [value]="month()" [max]="maxMonth" (valueChange)="setMonth($event)" />
      </label>
      <label>
        الحالة
        <select (change)="setStatus($event)">
          <option value="0" [selected]="status() === 0">الكل</option>
          <option value="1" [selected]="status() === 1">غير مدفوع</option>
          <option value="2" [selected]="status() === 2">مدفوع</option>
        </select>
      </label>
      <label>
        المجموعة
        <select (change)="setGroup($event)">
          <option value="">الكل</option>
          @for (g of groups(); track g.id) {
            <option [value]="g.id" [selected]="groupId() === g.id">{{ g.name }}</option>
          }
        </select>
      </label>
    </div>

    @if (page()?.summary; as s) {
      <section class="stats charge-summary" aria-label="ملخص الاشتراكات المعروضة">
        <div class="stat card">
          <span class="stat-label">المطلوب بعد الخصم</span>
          <span class="stat-value">{{ money(s.netPiasters) }}</span>
        </div>
        <div class="stat card">
          <span class="stat-label">الخصومات</span>
          <span class="stat-value">{{ money(s.discountPiasters) }}</span>
        </div>
        <div class="stat card">
          <span class="stat-label">المحصل</span>
          <span class="stat-value">{{ money(s.paidPiasters) }}</span>
        </div>
        <div class="stat card">
          <span class="stat-label">الباقي</span>
          <span class="stat-value">{{ money(s.remainingPiasters) }}</span>
        </div>
        <div class="stat card">
          <span class="stat-label">نسبة التحصيل</span>
          <span class="stat-value">{{ rate() }}</span>
        </div>
      </section>
    }

    @if (message(); as text) {
      <p class="status success" role="status">{{ text }}</p>
    }
    @if (error(); as text) {
      <p class="status error" role="alert">{{ text }}</p>
    }

    <table appCardLabels appListStart class="data compact">
      <thead>
        <tr>
          <th scope="col">الطالب</th>
          <th scope="col">المجموعة</th>
          <th scope="col">الاشتراك</th>
          <th scope="col">الخصم</th>
          <th scope="col">المطلوب</th>
          <th scope="col">المدفوع</th>
          <th scope="col">الباقي</th>
          <th scope="col"><span class="visually-hidden">إجراءات</span></th>
        </tr>
      </thead>
      <tbody>
        @for (c of page()?.items ?? []; track c.id) {
          <tr>
            <td class="phone-head">
              <a [routerLink]="['/students', c.studentId]">{{ c.studentName }}</a>
            </td>
            <td class="phone-head">{{ c.groupName }}</td>
            <!-- On a phone the fee and discount show only when there is a discount. -->
            <td class="phone-meta" [class.phone-hide]="!c.discountPiasters">
              {{ money(c.amountPiasters) }}
            </td>
            <td
              class="phone-meta"
              [class.phone-hide]="!c.discountPiasters"
              [title]="c.discountReason ?? ''"
            >
              {{ c.discountPiasters ? money(c.discountPiasters) : '—' }}
            </td>
            <td class="phone-meta">{{ money(c.netPiasters) }}</td>
            <td class="phone-meta">{{ money(c.paidPiasters) }}</td>
            <td class="phone-key">{{ money(c.remainingPiasters) }}</td>
            <td class="row-actions">
              @if (c.remainingPiasters > 0 && auth.can(permission.payments)) {
                <a
                  class="button"
                  routerLink="/payments/new"
                  [queryParams]="{ studentId: c.studentId }"
                  >تحصيل</a
                >
              }
              @if (auth.can(permission.discounts)) {
                <button type="button" class="secondary" (click)="editDiscount(c)">خصم</button>
              }
            </td>
          </tr>
          @if (edit()?.chargeId === c.id) {
            <tr class="inline-edit">
              <td colspan="8">
                <div class="toolbar">
                  <label>
                    الخصم بالجنيه
                    <input
                      id="discount-amount"
                      inputmode="decimal"
                      [value]="edit()!.amount"
                      (input)="updateEdit('amount', $any($event.target).value)"
                    />
                  </label>
                  <label class="search">
                    السبب
                    <input
                      id="discount-reason"
                      [maxLength]="reasonMaxLength"
                      [value]="edit()!.reason"
                      (input)="updateEdit('reason', $any($event.target).value)"
                    />
                  </label>
                  <div class="actions">
                    <button type="button" (click)="saveDiscount(c)" [disabled]="busy()">
                      حفظ الخصم
                    </button>
                    <button type="button" class="secondary" (click)="edit.set(null)">إلغاء</button>
                  </div>
                </div>
                @if (edit()!.error; as text) {
                  <p class="status error" role="alert">{{ text }}</p>
                }
              </td>
            </tr>
          }
        } @empty {
          <tr>
            <td colspan="8">
              {{ emptyText() }}
            </td>
          </tr>
        }
      </tbody>
    </table>

    @if (page(); as p) {
      <nav class="pager" aria-label="صفحات الاشتراكات">
        <button
          type="button"
          class="secondary"
          [disabled]="pageNumber() <= 1"
          (click)="goTo(pageNumber() - 1)"
        >
          السابق
        </button>
        <span>صفحة {{ p.page }} من {{ pageCount() }} · {{ count(p.total, 'charges') }}</span>
        <button
          type="button"
          class="secondary"
          [disabled]="pageNumber() >= pageCount()"
          (click)="goTo(pageNumber() + 1)"
        >
          التالي
        </button>
      </nav>
    }
  `,
})
export class ChargesPage implements OnInit {
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  private readonly api = inject(BillingApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly confirm = inject(ConfirmService);
  private readonly today = inject(Clock).today();
  private readonly destroyRef = inject(DestroyRef);
  private readonly searches = new Subject<string>();

  protected readonly reasonMaxLength = discountReasonMaxLength;
  /** Charges can be created up to next month. */
  protected readonly maxMonth = nextMonth(this.today.slice(0, 7));
  protected readonly month = signal(this.today.slice(0, 7));
  /** A link may ask for a status, e.g. ?status=1 for unpaid charges (home page). */
  protected readonly status = signal<ChargeStatusFilter>(
    readStatus(inject(ActivatedRoute).snapshot.queryParamMap.get('status')),
  );
  protected readonly groupId = signal<number | null>(null);
  protected readonly pageNumber = signal(1);
  protected readonly searchText = signal('');
  protected readonly search = signal('');
  protected readonly groups = signal<Group[]>([]);
  /** The filters the list shows now, for the export (managers; every page, not this one). */
  protected readonly exportParams = computed(() => ({
    month: this.month() || null,
    groupId: this.groupId(),
    status: this.status() || null,
    search: this.search() || null,
  }));
  protected readonly page = signal<ChargePage | null>(null);
  protected readonly edit = signal<DiscountEdit | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly count = countOf;
  /** Collected out of what is due after discount, rounded down so 100% means nothing is left. */
  protected readonly rate = computed(() => {
    const s = this.page()?.summary;
    if (!s || s.netPiasters <= 0) {
      return '—';
    }
    return `${Math.floor((s.paidPiasters * 100) / s.netPiasters)}%`;
  });
  protected readonly emptyText = computed(() => {
    if (this.page() === null) {
      return 'جاري التحميل…';
    }
    return this.search()
      ? 'لا توجد اشتراكات تطابق البحث في هذا الشهر.'
      : 'لا توجد اشتراكات لهذا الشهر.';
  });
  protected readonly pageCount = computed(() => {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1;
  });

  private readonly listStart = viewChild.required(ListStart);
  private request: { unsubscribe(): void } | null = null;

  ngOnInit(): void {
    this.searches
      .pipe(debounceTime(300), distinctUntilChanged(), takeUntilDestroyed(this.destroyRef))
      .subscribe((search) => {
        this.search.set(search);
        this.reset();
      });
    this.groupsApi
      .list({ includeArchived: true })
      .subscribe({ next: (groups) => this.groups.set(groups), error: () => undefined });
    this.load();
  }

  protected onSearch(value: string): void {
    this.searchText.set(value);
    this.searches.next(value.trim());
  }

  protected setMonth(value: string): void {
    if (/^\d{4}-\d{2}$/.test(value)) {
      this.month.set(value);
      this.reset();
    }
  }

  protected setStatus(event: Event): void {
    this.status.set(Number((event.target as HTMLSelectElement).value) as ChargeStatusFilter);
    this.reset();
  }

  protected setGroup(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    this.groupId.set(value ? Number(value) : null);
    this.reset();
  }

  protected goTo(page: number): void {
    this.pageNumber.set(page);
    this.load(true);
  }

  protected async generate(): Promise<void> {
    const month = this.month();
    if (
      this.busy() ||
      !(await this.confirm.ask(
        `إنشاء اشتراكات ${formatMonth(month)} لكل طلاب المجموعات في هذا الشهر؟ الاشتراكات الموجودة لن تتكرر.`,
        'إنشاء',
      ))
    ) {
      return;
    }
    this.busy.set(true);
    this.message.set(null);
    this.error.set(null);
    this.api.generate(month).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.message.set(
          `تم إنشاء ${countOf(result.created, 'newCharges')}، وكان موجودًا من قبل ${result.alreadyExisting}.`,
        );
        this.load();
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.error.set(failureText(error));
      },
    });
  }

  protected editDiscount(charge: Charge): void {
    this.edit.set({
      chargeId: charge.id,
      amount: charge.discountPiasters ? moneyInput(charge.discountPiasters) : '',
      reason: charge.discountReason ?? '',
      error: null,
    });
  }

  protected updateEdit(key: 'amount' | 'reason', value: string): void {
    this.edit.update((edit) => (edit ? { ...edit, [key]: value, error: null } : edit));
  }

  protected saveDiscount(charge: Charge): void {
    const edit = this.edit();
    if (!edit || this.busy()) {
      return;
    }
    const amount = edit.amount.trim() ? parseMoney(edit.amount) : 0;
    if (amount === null) {
      this.edit.set({ ...edit, error: 'اكتب المبلغ بالجنيه، بحد أقصى رقمين بعد العلامة العشرية.' });
      return;
    }
    if (amount > charge.amountPiasters) {
      this.edit.set({ ...edit, error: 'الخصم أكبر من قيمة الاشتراك.' });
      return;
    }
    this.busy.set(true);
    this.api.setDiscount(charge.id, amount, edit.reason.trim() || null).subscribe({
      next: (updated) => {
        this.busy.set(false);
        this.edit.set(null);
        this.page.update((page) =>
          page
            ? { ...page, items: page.items.map((c) => (c.id === updated.id ? updated : c)) }
            : page,
        );
      },
      error: (error: unknown) => {
        this.busy.set(false);
        this.edit.update((current) =>
          current ? { ...current, error: failureText(error) } : current,
        );
      },
    });
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected monthName(value: string): string {
    return formatMonth(value);
  }

  private reset(): void {
    this.pageNumber.set(1);
    this.edit.set(null);
    this.message.set(null);
    this.load();
  }

  private load(turned = false): void {
    this.request?.unsubscribe();
    this.error.set(null);
    this.request = this.api
      .charges({
        month: this.month(),
        groupId: this.groupId(),
        status: this.status(),
        search: this.search() || null,
        page: this.pageNumber() > 1 ? this.pageNumber() : undefined,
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
