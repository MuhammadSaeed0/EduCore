import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PlatformApi } from '../../core/api/platform.api';
import { BackupStatus, BackupsApi } from '../../core/api/backups.api';
import { AuthService } from '../../core/auth.service';
import { CentreLimitUsage, PlatformCentreSummary } from '../../core/api/models';
import { readApiFailure } from '../../shared/errors';
import { centreStatusNames, formatDateTime, planName } from '../../shared/format';
import { daysLeftText } from './billing.page';

/** A limit with a cap that the centre has used 90% of or more (a cap of 0 counts as reached). */
export function isNearLimit(limit: CentreLimitUsage): boolean {
  return limit.value !== null && limit.usage * 10 >= limit.value * 9;
}

/**
 * All centres on the platform: plan, status, primary domain, how many active students, groups
 * and accounts each has against its limits, and its latest own action. A centre at 90% or more
 * of any limit is marked, with the limits named, and so is one whose subscription ends within 14
 * days or has expired.
 */
@Component({
  selector: 'app-platform-centres-page',
  imports: [CardLabelsDirective, RouterLink],
  template: `
    <div class="page-header">
      <h1>السناتر</h1>
      @if (!auth.isPlatformViewer()) {
        <a class="button" routerLink="/centres/new">سنتر جديد</a>
      }
    </div>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (backup()?.overdue) {
      <p class="status warning backup-reminder" role="status">
        @if (backup()?.lastBackupAtUtc; as at) {
          آخر نسخة احتياطية للمنصة كانت يوم <bdi>{{ day(at) }}</bdi>، أي منذ أكثر من أسبوع.
        } @else {
          لم تُؤخذ أي نسخة احتياطية للمنصة بعد.
        }
        @if (auth.isPlatformSuperAdmin()) {
          <a routerLink="/platform-settings">تنزيل نسخة الآن</a>
        } @else {
          اطلب من مالك المنصة تنزيل نسخة.
        }
      </p>
    }

    <table appCardLabels class="data card compact centres-list">
      <thead>
        <tr>
          <th scope="col">السنتر</th>
          <th scope="col">الحالة</th>
          <th scope="col">المعرّف</th>
          <th scope="col">الخطة</th>
          <th scope="col">الطلاب</th>
          <th scope="col">المجموعات</th>
          <th scope="col">الحسابات</th>
          <th scope="col">آخر نشاط</th>
          <th scope="col">النطاق الأساسي</th>
        </tr>
      </thead>
      <tbody>
        @for (c of centres() ?? []; track c.id) {
          @let names = near(c);
          <tr [class.near-limit]="names.length > 0">
            <td class="phone-head">
              <a [routerLink]="['/centres', c.id]">{{ c.name }}</a>
              @if (names.length) {
                <span class="pill warning near-note">قارب الحد: {{ names.join('، ') }}</span>
              }
              @if (c.subscription.state === 2 || c.subscription.state === 3) {
                <a
                  class="pill subscription-note"
                  [class]="c.subscription.state === 3 ? 'negative' : 'warning'"
                  [routerLink]="['/centres', c.id]"
                  [queryParams]="{ tab: 'billing' }"
                  >الاشتراك: {{ daysLeft(c) }}</a
                >
              }
            </td>
            <td class="phone-head" [attr.data-status]="c.status">{{ statusNames[c.status] }}</td>
            <td class="phone-meta" dir="ltr">{{ c.slug }}</td>
            <td class="phone-meta">{{ plan(c.planCode) }}</td>
            @for (key of figures; track key) {
              @if (limit(c, key); as l) {
                <td class="phone-grid num" [class.near]="isNear(l)" [attr.data-figure]="key">
                  {{ l.value === null ? l.usage : l.usage + ' من ' + l.value }}
                </td>
              } @else {
                <td class="phone-grid num" [attr.data-figure]="key">—</td>
              }
            }
            @if (c.lastActivityUtc; as at) {
              <td class="phone-grid" [title]="dateTime(at)">{{ day(at) }}</td>
            } @else {
              <td class="phone-grid">لا يوجد</td>
            }
            <td class="phone-meta" dir="ltr">{{ c.primaryHostName ?? '—' }}</td>
          </tr>
        } @empty {
          <tr class="empty">
            <td colspan="9">{{ centres() === null ? 'جاري التحميل…' : 'لا توجد سناتر بعد.' }}</td>
          </tr>
        }
      </tbody>
    </table>
  `,
})
export class PlatformCentresPage implements OnInit {
  private readonly api = inject(PlatformApi);
  private readonly backups = inject(BackupsApi);
  protected readonly auth = inject(AuthService);

  /** The hosting keeps no backups: after a week without one, the home page says so. */
  protected readonly backup = signal<BackupStatus | null>(null);
  protected readonly centres = signal<PlatformCentreSummary[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly statusNames = centreStatusNames;
  protected readonly isNear = isNearLimit;

  /** The limits shown as columns: active students, active groups and active accounts. */
  protected readonly figures = ['students', 'groups', 'staff'];

  ngOnInit(): void {
    this.backups.platformStatus().subscribe({
      next: (status) => this.backup.set(status),
      error: () => undefined,
    });
    this.api.centres().subscribe({
      next: (centres) => this.centres.set(centres),
      error: (error: unknown) => {
        this.centres.set([]);
        this.error.set(readApiFailure(error).general);
      },
    });
  }

  protected daysLeft(c: PlatformCentreSummary): string {
    return daysLeftText(c.subscription);
  }

  protected plan(code: string): string {
    return planName(code);
  }

  protected limit(c: PlatformCentreSummary, key: string): CentreLimitUsage | undefined {
    return c.limits.find((l) => l.key === key);
  }

  /** The names of the limits the centre is close to, any limit, not only the columns. */
  protected near(c: PlatformCentreSummary): string[] {
    return c.limits.filter(isNearLimit).map((l) => l.name);
  }

  protected dateTime(utc: string): string {
    return formatDateTime(utc);
  }

  /** The day alone (Cairo time) keeps the column short; the time shows on hover. */
  protected day(utc: string): string {
    return formatDateTime(utc).split(' ')[0];
  }
}
