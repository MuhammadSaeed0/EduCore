import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BillingApi } from '../../core/api/billing.api';
import { PagedResult, PaymentListItem, PaymentQuery } from '../../core/api/models';
import { Clock } from '../../shared/clock';
import { readApiFailure } from '../../shared/errors';
import { ListStart } from '../../shared/list-start';
import { countOf, formatDate, formatMoney } from '../../shared/format';
import { DateInput } from '../../shared/date-input';

const pageSize = 50;

/** Payments received, newest first, for a date range (this month by default). */
@Component({
  selector: 'app-payments-page',
  imports: [DateInput, CardLabelsDirective, ListStart, RouterLink],
  template: `
    <div class="page-header">
      <h1>المدفوعات</h1>
      <a class="button" routerLink="/payments/new">تسجيل دفعة</a>
    </div>

    <div class="toolbar">
      <label>
        من
        <app-date-input [value]="query().from" [max]="today" (valueChange)="set('from', $event)" />
      </label>
      <label>
        إلى
        <app-date-input [value]="query().to" [max]="today" (valueChange)="set('to', $event)" />
      </label>
      <label class="toggle">
        <input type="checkbox" [checked]="query().includeVoided" (change)="toggleVoided()" />
        عرض الإيصالات الملغاة
      </label>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <table appCardLabels appListStart class="data">
      <thead>
        <tr>
          <th scope="col">رقم الإيصال</th>
          <th scope="col">التاريخ</th>
          <th scope="col">الطالب</th>
          <th scope="col">المبلغ</th>
          <th scope="col">استلم المبلغ</th>
        </tr>
      </thead>
      <tbody>
        @for (p of page()?.items ?? []; track p.id) {
          <tr [class.archived]="p.isVoided">
            <td>
              <a [routerLink]="['/payments', p.id]" dir="ltr">{{ p.receiptNumber }}</a>
              @if (p.isVoided) {
                <span class="badge">ملغي</span>
              }
            </td>
            <td dir="ltr">{{ date(p.paidOn) }}</td>
            <td>
              <a [routerLink]="['/students', p.studentId]">{{ p.studentName }}</a>
            </td>
            <td>{{ money(p.amountPiasters) }}</td>
            <td>{{ p.recordedByName }}</td>
          </tr>
        } @empty {
          <tr>
            <td colspan="5">
              {{ page() === null ? 'جاري التحميل…' : 'لا توجد مدفوعات في هذه الفترة.' }}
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
  protected readonly today = inject(Clock).today();

  protected readonly query = signal<
    Required<Pick<PaymentQuery, 'includeVoided' | 'page'>> & {
      from: string;
      to: string;
    }
  >({ from: `${this.today.slice(0, 7)}-01`, to: this.today, includeVoided: true, page: 1 });
  protected readonly page = signal<PagedResult<PaymentListItem> | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly count = countOf;
  protected readonly pageCount = computed(() => {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1;
  });

  private readonly listStart = viewChild.required(ListStart);
  private request: { unsubscribe(): void } | null = null;

  ngOnInit(): void {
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
