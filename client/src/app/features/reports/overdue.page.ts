import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal, viewChild } from '@angular/core';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { ExportButtonComponent } from '../../shared/export-button';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { BillingApi } from '../../core/api/billing.api';
import { AgingSummary, OverdueItem, PagedResult } from '../../core/api/models';
import { readApiFailure } from '../../shared/errors';
import { ListStart } from '../../shared/list-start';
import { countOf, formatMoney, formatMonth } from '../../shared/format';
import { ReportTabsComponent } from './report-tabs';
import { WhatsAppReminderComponent, reachableOnWhatsApp } from '../../shared/whatsapp-reminder';

function readAge(value: string | null): number {
  const age = Number(value);
  return Number.isInteger(age) && age >= 0 && age <= 3 ? age : 0;
}

/** Students with unpaid charges up to this month, largest amount first, with what is owed by age. */
@Component({
  selector: 'app-overdue-page',
  imports: [
    ExportButtonComponent,
    CardLabelsDirective,
    ListStart,
    RouterLink,
    ReportTabsComponent,
    WhatsAppReminderComponent,
  ],
  template: `
    <div class="page-header">
      <h1>المتأخرات</h1>
      @if (auth.can(permission.financeReports)) {
        <app-export-button
          url="/api/reports/overdue/export"
          fileName="overdue.csv"
          [params]="{ minAge: minAge() > 0 ? minAge() : null }"
        />
      }
    </div>
    <app-report-tabs />

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (aging(); as a) {
      <section class="card" aria-labelledby="aging-title">
        <h2 id="aging-title">أعمار الديون حتى {{ month(a.month) }}</h2>
        <table class="data aging stay-table">
          <thead>
            <tr>
              <th scope="col">العمر</th>
              <th scope="col">عدد الطلاب</th>
              <th scope="col">المبلغ</th>
            </tr>
          </thead>
          <tbody>
            @for (b of a.buckets; track b.age) {
              <tr [attr.data-age]="b.age">
                <th scope="row">{{ ageNames[b.age] }}</th>
                <td>{{ b.students }}</td>
                <td>{{ money(b.amountPiasters) }}</td>
              </tr>
            }
          </tbody>
          <tfoot>
            <tr>
              <th scope="row">الإجمالي</th>
              <td>{{ a.students }}</td>
              <td>{{ money(a.remainingPiasters) }}</td>
            </tr>
          </tfoot>
        </table>
      </section>
    }

    <div class="toolbar">
      <label>
        عرض
        <select id="min-age" (change)="setMinAge($any($event.target).value)">
          @for (age of ages; track age) {
            <option [value]="age" [selected]="age === minAge()">{{ filterNames[age] }}</option>
          }
        </select>
      </label>
    </div>

    <div appListStart class="table-scroll">
      <table appCardLabels class="data overdue compact">
        <thead>
          <tr>
            <th scope="col">الطالب</th>
            <th scope="col">الصف</th>
            <th scope="col">الموبايل</th>
            <th scope="col">موبايل ولي الأمر</th>
            <th scope="col">عدد الشهور</th>
            <th scope="col">منذ</th>
            <th scope="col">هذا الشهر</th>
            <th scope="col">متأخر شهر</th>
            <th scope="col">متأخر شهرين</th>
            <th scope="col">3 شهور فأكثر</th>
            <th scope="col">الإجمالي</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (o of page()?.items ?? []; track o.studentId) {
            <tr>
              <td class="phone-head">
                <a [routerLink]="['/students', o.studentId]">{{ o.studentName }}</a>
                @if (!o.isActive) {
                  <span class="badge">مؤرشف</span>
                }
              </td>
              <td class="phone-head">{{ o.gradeName }}</td>
              <td class="phone-meta">
                @if (o.phone) {
                  <a class="tel" [href]="'tel:' + o.phone" dir="ltr">{{ o.phone }}</a>
                }
              </td>
              <td class="phone-meta">
                @if (o.guardianPhone) {
                  <a class="tel" [href]="'tel:' + o.guardianPhone" dir="ltr">{{
                    o.guardianPhone
                  }}</a>
                }
              </td>
              <td class="phone-meta">{{ o.months }}</td>
              <td class="phone-meta">{{ month(o.oldestMonth) }}</td>
              <td class="phone-grid">{{ money(o.thisMonthPiasters) }}</td>
              <td class="phone-grid">{{ money(o.oneMonthLatePiasters) }}</td>
              <td class="phone-grid">{{ money(o.twoMonthsLatePiasters) }}</td>
              <td class="phone-grid">{{ money(o.olderPiasters) }}</td>
              <td class="phone-key">{{ money(o.remainingPiasters) }}</td>
              <td class="row-actions">
                @if (auth.can(permission.payments)) {
                  <a
                    class="button"
                    routerLink="/payments/new"
                    [queryParams]="{ studentId: o.studentId }"
                    >تحصيل</a
                  >
                }
                @if (reachable(o)) {
                  <app-whatsapp-reminder [studentId]="o.studentId" [studentName]="o.studentName" />
                }
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="12">{{ page() === null ? 'جاري التحميل…' : 'لا توجد متأخرات.' }}</td>
            </tr>
          }
        </tbody>
      </table>
    </div>

    @if (page(); as p) {
      <nav class="pager" aria-label="صفحات المتأخرات">
        <button
          type="button"
          class="secondary"
          [disabled]="p.page <= 1"
          (click)="turnTo(p.page - 1)"
        >
          السابق
        </button>
        <span>صفحة {{ p.page }} من {{ pageCount() }} · {{ count(p.total, 'students') }}</span>
        <button
          type="button"
          class="secondary"
          [disabled]="p.page >= pageCount()"
          (click)="turnTo(p.page + 1)"
        >
          التالي
        </button>
      </nav>
    }
  `,
})
export class OverduePage implements OnInit {
  private readonly api = inject(BillingApi);
  private readonly listStart = viewChild.required(ListStart);

  protected readonly ages = [0, 1, 2, 3];
  protected readonly ageNames = ['هذا الشهر', 'متأخر شهر', 'متأخر شهرين', 'متأخر 3 شهور فأكثر'];
  protected readonly filterNames = [
    'كل المتأخرات',
    'المتأخر شهرًا فأكثر',
    'المتأخر شهرين فأكثر',
    'المتأخر 3 شهور فأكثر',
  ];

  protected readonly aging = signal<AgingSummary | null>(null);
  /** A link may ask for a filter, e.g. ?minAge=1 for earlier months only (home page). */
  protected readonly minAge = signal(
    readAge(inject(ActivatedRoute).snapshot.queryParamMap.get('minAge')),
  );
  protected readonly page = signal<PagedResult<OverdueItem> | null>(null);
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  protected readonly error = signal<string | null>(null);
  protected readonly count = countOf;
  protected readonly pageCount = computed(() => {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1;
  });

  ngOnInit(): void {
    this.api.aging().subscribe({
      next: (aging) => this.aging.set(aging),
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
    this.goTo(1);
  }

  protected setMinAge(value: string): void {
    this.minAge.set(Number(value));
    this.page.set(null);
    this.goTo(1);
  }

  protected turnTo(page: number): void {
    this.goTo(page, true);
  }

  private goTo(page: number, turned = false): void {
    this.error.set(null);
    const minAge = this.minAge();
    this.api.overdue(page, undefined, minAge).subscribe({
      // A slower answer for a filter no longer chosen is dropped.
      next: (result) => {
        if (minAge === this.minAge()) {
          this.page.set(result);
          if (turned) {
            this.listStart().show();
          }
        }
      },
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  /** The reminder goes to the guardian's mobile, or else the student's. */
  protected reachable(o: OverdueItem): boolean {
    return reachableOnWhatsApp(o.guardianPhone) || reachableOnWhatsApp(o.phone);
  }

  protected money(piasters: number): string {
    return formatMoney(piasters);
  }

  protected month(value: string): string {
    return formatMonth(value);
  }
}
