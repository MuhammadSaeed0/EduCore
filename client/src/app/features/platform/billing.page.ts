import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BillingOverview, CentreBillingRow, SubscriptionState } from '../../core/api/models';
import { PlatformApi } from '../../core/api/platform.api';
import { AuthService } from '../../core/auth.service';
import { CardLabelsDirective } from '../../shared/card-labels';
import { readApiFailure } from '../../shared/errors';
import { countOf, formatDate, formatMoney, planName } from '../../shared/format';

/** What a state is called on its badge; an active centre needs none. */
export const subscriptionBadges: Record<SubscriptionState, { text: string; tone: string } | null> =
  {
    0: { text: 'بدون اشتراك', tone: '' },
    1: null,
    2: { text: 'ينتهي خلال 14 يومًا', tone: 'warning' },
    3: { text: 'منتهي', tone: 'negative' },
    4: { text: 'لم يبدأ بعد', tone: '' },
  };

/** "10 أيام باقية", "باقي يوم واحد", "انتهى منذ 3 أيام", "ينتهي اليوم". */
export function daysLeftText(row: Pick<CentreBillingRow, 'daysLeft'>): string {
  const days = row.daysLeft;
  if (days === null) {
    return '—';
  }
  if (days === 0) {
    return 'ينتهي اليوم';
  }
  if (days > 0) {
    return `باقي ${countOf(days, 'days')}`;
  }
  // After "منذ" the dual takes the genitive form.
  return days === -2 ? 'انتهى منذ يومين' : `انتهى منذ ${countOf(-days, 'days')}`;
}

/** What the centre owes; below zero it has paid ahead. */
export function owedText(piasters: number): string {
  return piasters < 0 ? `مدفوع مقدمًا ${formatMoney(-piasters)}` : formatMoney(piasters);
}

type Filter = 'all' | 'attention' | 'expired' | 'none';

/**
 * What the platform bills each centre: the plan, when the paid period ends and how many days are
 * left, what is owed and the last payment, with this month's money in and the renewals due in
 * the next 30 days. Nothing here acts on a centre; it is for following up by hand.
 */
@Component({
  selector: 'app-platform-billing-page',
  imports: [CardLabelsDirective, RouterLink],
  template: `
    <h1>اشتراكات السناتر</h1>

    @if (error(); as message) {
      <p class="status error" role="alert">{{ message }}</p>
    }

    @if (overview(); as o) {
      <section class="stats billing-summary" aria-label="ملخص اشتراكات السناتر">
        <div class="stat card">
          <span class="stat-label">المستلم هذا الشهر</span>
          <span class="stat-value received">{{ money(o.receivedThisMonthPiasters) }}</span>
        </div>
        <div class="stat card">
          <span class="stat-label">تجديدات خلال 30 يومًا</span>
          <span class="stat-value renewals">{{ renewals(o) }}</span>
        </div>
        <div class="stat card">
          <span class="stat-label">المستحق على السناتر</span>
          <span class="stat-value owed">{{ money(totalOwed()) }}</span>
        </div>
      </section>
    }

    <div class="toolbar">
      <label>
        عرض
        <select id="billing-filter" (change)="filter.set($any($event.target).value)">
          <option value="all">كل السناتر</option>
          <option value="attention">ينتهي قريبًا أو منتهي</option>
          <option value="expired">المنتهي فقط</option>
          <option value="none">بدون اشتراك</option>
        </select>
      </label>
    </div>

    <table appCardLabels class="data card compact billing-list">
      <thead>
        <tr>
          <th scope="col">السنتر</th>
          <th scope="col">الخطة</th>
          <th scope="col">نهاية الفترة</th>
          <th scope="col">الأيام</th>
          <th scope="col">المستحق</th>
          <th scope="col">آخر دفعة</th>
          @if (!readOnly()) {
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          }
        </tr>
      </thead>
      <tbody>
        @for (r of shown(); track r.centreId) {
          <tr [attr.data-centre]="r.centreId" [attr.data-state]="r.state">
            <td class="phone-head">
              <a [routerLink]="['/centres', r.centreId]" [queryParams]="{ tab: 'billing' }">{{
                r.name
              }}</a>
              @if (badges[r.state]; as badge) {
                &ngsp;<span class="pill state-badge" [class]="badge.tone">{{ badge.text }}</span>
              }
            </td>
            <td class="phone-meta">{{ plan(r.periodPlanCode ?? r.planCode) }}</td>
            <td class="phone-meta ends">{{ r.coveredUntil ? date(r.coveredUntil) : '—' }}</td>
            <td class="phone-meta days">{{ daysLeft(r) }}</td>
            <td class="phone-key owed" [class.loss]="r.owedPiasters > 0">
              {{ owed(r.owedPiasters) }}
            </td>
            <td class="phone-meta last-payment">
              @if (r.lastPaymentOn) {
                {{ date(r.lastPaymentOn) }} · {{ money(r.lastPaymentPiasters ?? 0) }}
              } @else {
                لا يوجد
              }
            </td>
            @if (!readOnly()) {
              <td [class.row-actions]="r.state !== 0">
                @if (r.state !== 0) {
                  <a
                    class="button renew"
                    [routerLink]="['/centres', r.centreId]"
                    [queryParams]="{ tab: 'billing', renew: 1 }"
                    [attr.aria-label]="'تجديد اشتراك ' + r.name"
                    >تجديد</a
                  >
                }
              </td>
            }
          </tr>
        } @empty {
          <tr class="empty">
            <td [attr.colspan]="readOnly() ? 6 : 7">
              {{ overview() === null ? 'جاري التحميل…' : 'لا توجد سناتر بهذا الوصف.' }}
            </td>
          </tr>
        }
      </tbody>
    </table>
  `,
})
export class PlatformBillingPage implements OnInit {
  private readonly api = inject(PlatformApi);
  /** A view-only account is offered no renewal; the API refuses its changes anyway. */
  protected readonly readOnly = inject(AuthService).isPlatformViewer;

  protected readonly overview = signal<BillingOverview | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly filter = signal<Filter>('all');
  protected readonly badges = subscriptionBadges;

  /** Expired first, then ending soon, then by days left; centres without a period last. */
  protected readonly shown = computed(() => {
    const rows = this.overview()?.centres ?? [];
    const keep: Record<Filter, (r: CentreBillingRow) => boolean> = {
      all: () => true,
      attention: (r) => r.state === 2 || r.state === 3,
      expired: (r) => r.state === 3,
      none: (r) => r.state === 0,
    };
    return rows
      .filter(keep[this.filter()])
      .sort((a, b) => (a.daysLeft ?? Infinity) - (b.daysLeft ?? Infinity));
  });

  protected readonly totalOwed = computed(() =>
    (this.overview()?.centres ?? []).reduce((sum, r) => sum + Math.max(0, r.owedPiasters), 0),
  );

  ngOnInit(): void {
    this.api.billing().subscribe({
      next: (overview) => this.overview.set(overview),
      error: (error: unknown) => {
        this.overview.set({
          today: '',
          receivedThisMonthPiasters: 0,
          renewalsDue: 0,
          renewalsDuePiasters: 0,
          centres: [],
        });
        this.error.set(readApiFailure(error).general);
      },
    });
  }

  protected renewals(o: BillingOverview): string {
    return o.renewalsDue === 0
      ? 'لا يوجد'
      : `${countOf(o.renewalsDue, 'centres')} · ${formatMoney(o.renewalsDuePiasters)}`;
  }

  protected daysLeft(r: CentreBillingRow): string {
    return daysLeftText(r);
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
}
