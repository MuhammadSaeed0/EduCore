import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BillingApi } from '../../core/api/billing.api';
import { OverdueItem, PagedResult } from '../../core/api/models';
import { readApiFailure } from '../../shared/errors';
import { formatMoney, formatMonth } from '../../shared/format';
import { ReportTabsComponent } from './report-tabs';

/** Students with unpaid charges up to this month, largest amount first. */
@Component({
  selector: 'app-overdue-page',
  imports: [RouterLink, ReportTabsComponent],
  template: `
    <h1>المتأخرات</h1>
    <app-report-tabs />

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <table class="data">
      <thead>
        <tr>
          <th scope="col">الطالب</th>
          <th scope="col">الصف</th>
          <th scope="col">الموبايل</th>
          <th scope="col">موبايل ولي الأمر</th>
          <th scope="col">عدد الشهور</th>
          <th scope="col">منذ</th>
          <th scope="col">المتأخر</th>
          <th scope="col"><span class="visually-hidden">إجراءات</span></th>
        </tr>
      </thead>
      <tbody>
        @for (o of page()?.items ?? []; track o.studentId) {
          <tr>
            <td>
              <a [routerLink]="['/students', o.studentId]">{{ o.studentName }}</a>
              @if (!o.isActive) {
                <span class="badge">مؤرشف</span>
              }
            </td>
            <td>{{ o.gradeName }}</td>
            <td dir="ltr">{{ o.phone }}</td>
            <td dir="ltr">{{ o.guardianPhone }}</td>
            <td>{{ o.months }}</td>
            <td>{{ month(o.oldestMonth) }}</td>
            <td>{{ money(o.remainingPiasters) }}</td>
            <td class="row-actions">
              <a
                class="button"
                routerLink="/payments/new"
                [queryParams]="{ studentId: o.studentId }"
                >تحصيل</a
              >
            </td>
          </tr>
        } @empty {
          <tr>
            <td colspan="8">{{ page() === null ? 'جاري التحميل…' : 'لا توجد متأخرات.' }}</td>
          </tr>
        }
      </tbody>
    </table>

    @if (page(); as p) {
      <nav class="pager" aria-label="صفحات المتأخرات">
        <button type="button" class="secondary" [disabled]="p.page <= 1" (click)="goTo(p.page - 1)">
          السابق
        </button>
        <span>صفحة {{ p.page }} من {{ pageCount() }} · {{ p.total }} طالب</span>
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
export class OverduePage implements OnInit {
  private readonly api = inject(BillingApi);

  protected readonly page = signal<PagedResult<OverdueItem> | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly pageCount = computed(() => {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1;
  });

  ngOnInit(): void {
    this.goTo(1);
  }

  protected goTo(page: number): void {
    this.error.set(null);
    this.api.overdue(page).subscribe({
      next: (result) => this.page.set(result),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected month(value: string): string {
    return formatMonth(value);
  }
}
