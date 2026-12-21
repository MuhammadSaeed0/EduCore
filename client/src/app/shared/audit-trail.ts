import { CardLabelsDirective } from './card-labels';
import {
  Component,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';
import { AuditApi } from '../core/api/audit.api';
import { AuditArea, AuditItem, PagedResult } from '../core/api/models';
import { auditActionName, auditAreaNames, describeAudit } from './audit';
import { readApiFailure } from './errors';
import { countOperations, formatDateTime } from './format';

/**
 * The audit trail, newest first, filterable by area. Shows the signed-in manager's centre, or,
 * with `centreId`, that centre on the platform site.
 */
@Component({
  imports: [CardLabelsDirective],
  selector: 'app-audit-trail',
  template: `
    <div class="toolbar">
      <label>
        النوع
        <select (change)="setArea($any($event.target).value)">
          <option value="">الكل</option>
          @for (area of areas(); track area) {
            <option [value]="area">{{ areaNames[area] }}</option>
          }
        </select>
      </label>
      <button type="button" class="secondary" (click)="goTo(1)">تحديث</button>
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    <table appCardLabels class="data">
      <thead>
        <tr>
          <th scope="col">الوقت</th>
          <th scope="col">بواسطة</th>
          <th scope="col">العملية</th>
          <th scope="col">التفاصيل</th>
        </tr>
      </thead>
      <tbody>
        @for (e of page()?.items ?? []; track e.id) {
          <tr>
            <td dir="ltr" class="nowrap">{{ time(e) }}</td>
            <td>
              {{ e.actorName }}
              @if (e.byPlatform) {
                <span class="badge">إدارة المنصة</span>
              }
            </td>
            <td>{{ actionName(e) }}</td>
            <td>{{ describe(e) }}</td>
          </tr>
        } @empty {
          <tr>
            <td colspan="4">{{ page() === null ? 'جاري التحميل…' : 'لا توجد عمليات مسجلة.' }}</td>
          </tr>
        }
      </tbody>
    </table>

    @if (page(); as p) {
      <nav class="pager" aria-label="صفحات السجل">
        <button
          type="button"
          class="secondary"
          [disabled]="p.page <= 1"
          (click)="turnTo(p.page - 1)"
        >
          السابق
        </button>
        <span>صفحة {{ p.page }} من {{ pageCount() }} · {{ count(p.total) }}</span>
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
export class AuditTrailComponent implements OnInit {
  private readonly api = inject(AuditApi);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  /** A centre on the platform site; leave out for the signed-in manager's own centre. */
  readonly centreId = input<number | null>(null);

  protected readonly areaNames = auditAreaNames;
  protected readonly count = countOperations;
  protected readonly areas = computed<AuditArea[]>(() =>
    this.centreId() === null
      ? ['payments', 'charges', 'expenses', 'payroll', 'exams', 'students', 'settings', 'platform']
      : ['platform', 'payments', 'charges', 'expenses', 'payroll', 'exams', 'students', 'settings'],
  );
  protected readonly page = signal<PagedResult<AuditItem> | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly pageCount = computed(() => {
    const p = this.page();
    return p ? Math.max(1, Math.ceil(p.total / p.pageSize)) : 1;
  });
  private area: AuditArea | null = null;

  ngOnInit(): void {
    this.goTo(1);
  }

  protected setArea(value: string): void {
    this.area = value ? (value as AuditArea) : null;
    this.goTo(1);
  }

  /** The pager sits under a long list: the new page is read from its first entry. */
  protected turnTo(page: number): void {
    this.goTo(page, () => this.host.nativeElement.scrollIntoView?.({ block: 'start' }));
  }

  protected goTo(page: number, shown?: () => void): void {
    this.error.set(null);
    const centreId = this.centreId();
    const request =
      centreId === null
        ? this.api.list(this.area, page)
        : this.api.forCentre(centreId, this.area, page);
    request.subscribe({
      next: (result) => {
        this.page.set(result);
        if (shown) {
          afterNextRender(shown, { injector: this.injector });
        }
      },
      error: (error: unknown) => this.error.set(readApiFailure(error).general),
    });
  }

  protected time(e: AuditItem): string {
    return formatDateTime(e.createdAtUtc);
  }

  protected actionName(e: AuditItem): string {
    return auditActionName(e.action);
  }

  protected describe(e: AuditItem): string {
    return describeAudit(e);
  }
}
