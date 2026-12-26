import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, DestroyRef, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { ExportButtonComponent } from '../../shared/export-button';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Subject, debounceTime, distinctUntilChanged } from 'rxjs';
import { BillingApi } from '../../core/api/billing.api';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { PaymentMethod, PaymentPage, PaymentQuery, PaymentRecorder } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { ListStart } from '../../shared/list-start';
import {
  countOf,
  formatDate,
  formatMoney,
  paymentMethodNames,
  paymentMethods,
} from '../../shared/format';
import { DateInput } from '../../shared/date-input';

const pageSize = 50;

/**
 * Payments received, newest first, for a date range (this month by default): searched by receipt
 * number, phone or name, filtered by who received them and how they were paid, with the period's
 * total.
 */
@Component({
  selector: 'app-payments-page',
  imports: [ExportButtonComponent, DateInput, CardLabelsDirective, ListStart, RouterLink],
  template: `
    <div class="page-header">
      <h1>المدفوعات</h1>
      <div class="actions">
        @if (auth.can(permission.financeReports)) {
          <app-export-button
            url="/api/payments/export"
            fileName="payments.csv"
            [params]="exportParams()"
          />
        }
        @if (auth.can(permission.payments)) {
          <a class="button" routerLink="/payments/new">تسجيل دفعة</a>
        }
      </div>
    </div>

    <div class="toolbar">
      <label class="search">
        <span class="visually-hidden">بحث</span>
        <input
          id="payments-search"
          type="search"
          placeholder="دوّر برقم الإيصال أو الاسم أو الموبايل"
          [value]="searchText()"
          (input)="onSearch($any($event.target).value)"
        />
      </label>
      <label>
        من
        <app-date-input [value]="query().from" [max]="today" (valueChange)="set('from', $event)" />
      </label>
      <label>
        إلى
        <app-date-input [value]="query().to" [max]="today" (valueChange)="set('to', $event)" />
      </label>
      @if (recorders().length > 1 || query().recordedBy) {
        <label>
          استلم المبلغ
          <select id="payments-recorder" (change)="setRecorder($any($event.target).value)">
            <option value="" [selected]="!query().recordedBy">الكل</option>
            @for (r of recorders(); track r.userId) {
              <option [value]="r.userId" [selected]="query().recordedBy?.userId === r.userId">
                {{ r.name }}
              </option>
            }
          </select>
        </label>
      }
      <label>
        طريقة الدفع
        <select id="payments-method" (change)="setMethod($any($event.target).value)">
          <option value="" [selected]="!query().method">الكل</option>
          @for (m of methods; track m) {
            <option [value]="m" [selected]="query().method === m">{{ methodNames[m] }}</option>
          }
        </select>
      </label>
      <label class="toggle">
        <input type="checkbox" [checked]="query().includeVoided" (change)="toggleVoided()" />
        عرض الإيصالات الملغاة
      </label>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (page(); as p) {
      <p class="total">إجمالي المستلم في هذه الفترة: {{ money(p.amountPiasters) }}</p>
      @if (p.refundedPiasters > 0) {
        <p class="muted total-refunded">
          رُد منها للطلاب: {{ money(p.refundedPiasters) }}، والصافي
          {{ money(p.amountPiasters - p.refundedPiasters) }}.
        </p>
      }
      @if (query().includeVoided) {
        <p class="muted total-note">الإيصالات الملغاة تظهر في القائمة ولا تدخل في الإجمالي.</p>
      }
    }

    <table appCardLabels appListStart class="data compact">
      <thead>
        <tr>
          <th scope="col">رقم الإيصال</th>
          <th scope="col">التاريخ</th>
          <th scope="col">الطالب</th>
          <th scope="col">المبلغ</th>
          <th scope="col">طريقة الدفع</th>
          <th scope="col">استلم المبلغ</th>
        </tr>
      </thead>
      <tbody>
        @for (p of page()?.items ?? []; track p.id) {
          <tr [class.archived]="p.isVoided">
            <td class="phone-meta">
              <a [routerLink]="['/payments', p.id]" dir="ltr">{{ p.receiptNumber }}</a>
              @if (p.isVoided) {
                <span class="badge">ملغي</span>
              }
              @if (p.refundedPiasters > 0) {
                <span class="badge">رُد {{ money(p.refundedPiasters) }}</span>
              }
            </td>
            <td class="phone-meta" dir="ltr">{{ date(p.paidOn) }}</td>
            <td class="phone-head">
              <a [routerLink]="['/students', p.studentId]">{{ p.studentName }}</a>
            </td>
            <td class="phone-key">{{ money(p.amountPiasters) }}</td>
            <td class="phone-meta" [attr.data-method]="p.method">{{ methodNames[p.method] }}</td>
            <td class="phone-meta">{{ p.recordedByName }}</td>
          </tr>
        } @empty {
          <tr>
            <td colspan="6">
              {{ emptyText() }}
            </td>
          </tr>
        }
      </tbody>
    </table>

    @if (page(); as p) {
      <nav class="pager" aria-label="صفحات المدفوعات">
        <button type="button" class="secondary" [disabled]="p.page <= 1" (click)="goTo(p.page - 1)">
          السابق
        </button>
        <span>صفحة {{ p.page }} من {{ pageCount() }} · {{ count(p.total, 'receipts') }}</span>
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
  `,
})
export class PaymentsPage implements OnInit {
  private readonly api = inject(BillingApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly searches = new Subject<string>();
  protected readonly today = inject(Clock).today();

  protected readonly query = signal<
    Required<Pick<PaymentQuery, 'includeVoided' | 'page'>> & {
      from: string;
      to: string;
      search: string;
      /** Kept with its name, so the choice still shows in a period where they received nothing. */
      recordedBy: PaymentRecorder | null;
      method: PaymentMethod | null;
    }
  >({
    from: `${this.today.slice(0, 7)}-01`,
    to: this.today,
    includeVoided: true,
    page: 1,
    search: '',
    recordedBy: null,
    method: null,
  });
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  /** The filters the list shows now, for the export (managers; every page, not this one). */
  protected readonly exportParams = computed(() => {
    const q = this.query();
    return {
      from: q.from || null,
      to: q.to || null,
      includeVoided: q.includeVoided ? null : false,
      search: q.search.trim() || null,
      recordedBy: q.recordedBy?.userId ?? null,
      method: q.method,
    };
  });
  protected readonly methods = paymentMethods;
  protected readonly methodNames = paymentMethodNames;
  protected readonly searchText = signal('');
  protected readonly page = signal<PaymentPage | null>(null);
  protected readonly recorders = computed(() => {
    const list = this.page()?.recorders ?? [];
    const chosen = this.query().recordedBy;
    return chosen && !list.some((r) => r.userId === chosen.userId) ? [...list, chosen] : list;
  });
  protected readonly emptyText = computed(() => {
    if (this.page() === null) {
      return 'جاري التحميل…';
    }
    const q = this.query();
    return q.search || q.recordedBy || q.method
      ? 'لا توجد مدفوعات تطابق البحث في هذه الفترة.'
      : 'لا توجد مدفوعات في هذه الفترة.';
  });
  protected readonly error = signal<string | null>(null);
  protected readonly count = countOf;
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
        this.query.update((q) => ({ ...q, search, page: 1 }));
        this.load();
      });
    this.load();
  }

  protected onSearch(value: string): void {
    this.searchText.set(value);
    this.searches.next(value.trim());
  }

  protected setRecorder(value: string): void {
    const recordedBy = this.recorders().find((r) => r.userId === Number(value)) ?? null;
    this.query.update((q) => ({ ...q, recordedBy, page: 1 }));
    this.load();
  }

  protected setMethod(value: string): void {
    const method = paymentMethods.find((m) => m === Number(value)) ?? null;
    this.query.update((q) => ({ ...q, method, page: 1 }));
    this.load();
  }

  protected set(key: 'from' | 'to', value: string): void {
    this.query.update((q) => ({ ...q, [key]: value, page: 1 }));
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
      .payments({
        from: q.from || null,
        to: q.to || null,
        includeVoided: q.includeVoided,
        search: q.search || null,
        recordedBy: q.recordedBy?.userId ?? null,
        method: q.method,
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
