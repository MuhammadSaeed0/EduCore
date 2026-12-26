import { CardLabelsDirective } from '../../shared/card-labels';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { SetupChecklistComponent } from './setup-checklist';
import { TrendChartComponent } from './trend-chart';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';
import { GroupsApi } from '../../core/api/groups.api';
import { Group, Schedule, SessionChange } from '../../core/api/models';
import { SessionChangesApi } from '../../core/api/session-changes.api';
import { StudentsApi } from '../../core/api/students.api';
import { TeachersApi } from '../../core/api/teachers.api';
import { Clock } from '../../shared/clock';
import { IconComponent } from '../../shared/icon';
import { sessionsOn } from '../../shared/session-changes';
import { ThemePickerComponent } from '../../shared/theme-picker';
import { ThemeService } from '../../core/theme.service';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { BillingApi } from '../../core/api/billing.api';
import { formatLongDate, formatMoney, formatMonth, formatTime } from '../../shared/format';

/**
 * Landing page after sign-in: the day, a few counts, quick links and today's groups. Managers of
 * a centre that is not set up yet first see what is missing (the setup checklist). Managers of a
 * centre with billing also see the money: received today, what is left of this month's charges and
 * what earlier months still owe, each linking to its page. The last six months close the page,
 * for managers of a centre with billing or attendance.
 */
@Component({
  selector: 'app-home-page',
  imports: [
    CardLabelsDirective,
    RouterLink,
    IconComponent,
    SetupChecklistComponent,
    ThemePickerComponent,
    TrendChartComponent,
  ],
  template: `
    <div class="page-header">
      <h1>{{ title }}</h1>
      <div class="actions">
        @if (auth.can(permission.students)) {
          <a class="button secondary" routerLink="/students/new">طالب جديد</a>
        }
        @if (billingOn() && auth.can(permission.payments)) {
          <a class="button" routerLink="/payments/new">تسجيل دفعة</a>
        }
      </div>
    </div>

    @if (manager()) {
      <app-setup-checklist />
    }

    <div class="stats home-stats">
      <a class="stat card" routerLink="/students">
        <span class="stat-icon"><app-icon name="students" /></span>
        <span class="stat-label">الطلاب النشطون</span>
        <span class="stat-value">{{ students() ?? '—' }}</span>
      </a>
      <a class="stat card" routerLink="/groups">
        <span class="stat-icon"><app-icon name="groups" /></span>
        <span class="stat-label">المجموعات النشطة</span>
        <span class="stat-value">{{ groups() ?? '—' }}</span>
      </a>
      <a class="stat card" routerLink="/teachers">
        <span class="stat-icon"><app-icon name="teacher" /></span>
        <span class="stat-label">المدرسون</span>
        <span class="stat-value">{{ teachers() ?? '—' }}</span>
      </a>
    </div>

    @if (showMoney()) {
      <div class="stats home-money" role="group" aria-label="الفلوس">
        <a class="stat card" routerLink="/reports/daily">
          <span class="stat-icon"><app-icon name="payments" /></span>
          <span class="stat-label">المحصل اليوم</span>
          <span class="stat-value">{{ amount(receivedToday()) }}</span>
        </a>
        <a class="stat card" routerLink="/charges" [queryParams]="{ status: 1 }">
          <span class="stat-icon"><app-icon name="charges" /></span>
          <span class="stat-label">الباقي من اشتراكات {{ monthName }}</span>
          <span class="stat-value">{{ amount(monthRemaining()) }}</span>
        </a>
        <a class="stat card" routerLink="/reports/overdue" [queryParams]="{ minAge: 1 }">
          <span class="stat-icon"><app-icon name="reports" /></span>
          <span class="stat-label">متأخرات الشهور السابقة</span>
          <span class="stat-value">{{ amount(overdueEarlier()) }}</span>
        </a>
      </div>
    }

    <section class="card" aria-labelledby="today-title">
      <h2 id="today-title">مجموعات اليوم</h2>
      <table appCardLabels class="data">
        <thead>
          <tr>
            <th scope="col">المجموعة</th>
            <th scope="col">الموعد</th>
            <th scope="col"><span class="visually-hidden">إجراءات</span></th>
          </tr>
        </thead>
        <tbody>
          @for (item of todayGroups(); track item.group.id + '-' + item.slot.startTime) {
            <tr>
              <td>
                <a [routerLink]="['/groups', item.group.id]">{{ item.group.name }}</a>
              </td>
              <td>
                {{ time(item.slot.startTime) }} - {{ time(item.slot.endTime) }}
                @if (item.slot.cancelled; as cancelled) {
                  <span class="pill warning">ملغية</span>
                  <span class="muted">{{ cancelled.reason }}</span>
                }
                @if (item.slot.makeUp) {
                  <span class="pill">تعويضية</span>
                }
              </td>
              <td class="row-actions">
                @if (attendanceOn() && !item.slot.cancelled) {
                  <a class="button" [routerLink]="['/groups', item.group.id, 'attendance', today]">
                    تسجيل الحضور
                  </a>
                }
              </td>
            </tr>
          } @empty {
            <tr>
              <td colspan="3">{{ groupList() === null ? '…' : 'لا توجد مجموعات اليوم.' }}</td>
            </tr>
          }
        </tbody>
      </table>
    </section>

    @if (showTrend()) {
      <app-trend-chart />
    }

    @if (manager() && themes.canSwitch()) {
      <app-theme-picker />
    }
  `,
})
export class HomePage implements OnInit {
  private readonly groupsApi = inject(GroupsApi);
  private readonly changesApi = inject(SessionChangesApi);
  private readonly teachersApi = inject(TeachersApi);
  private readonly studentsApi = inject(StudentsApi);
  private readonly centres = inject(CentreService);
  private readonly billing = inject(BillingApi);
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  /** Only managers choose how the app looks. */
  protected readonly manager = this.auth.isManager;
  /** The platform allows this centre more than one design (theme_switcher on). */
  protected readonly themes = inject(ThemeService);
  protected readonly attendanceOn = computed(() => this.centres.hasFeature(Feature.attendance));
  protected readonly billingOn = computed(() => this.centres.hasFeature(Feature.billing));
  /** The money totals need the finance reports permission, and only when the centre has billing. */
  protected readonly showMoney = computed(
    () => this.auth.can(Permission.financeReports) && this.billingOn(),
  );
  /** Managers only, like the server's answer, and only when there is something to draw. */
  protected readonly showTrend = computed(
    () =>
      this.manager() &&
      this.centres.hasFeature(Feature.trend) &&
      (this.billingOn() || this.attendanceOn()),
  );
  protected readonly receivedToday = signal<number | null>(null);
  protected readonly monthRemaining = signal<number | null>(null);
  protected readonly overdueEarlier = signal<number | null>(null);

  protected readonly students = signal<number | null>(null);
  protected readonly groups = signal<number | null>(null);
  protected readonly teachers = signal<number | null>(null);
  protected readonly today = inject(Clock).today();
  protected readonly title = formatLongDate(this.today);
  protected readonly monthName = formatMonth(this.today.slice(0, 7));
  protected readonly groupList = signal<Group[] | null>(null);

  /** Today's cancelled and make-up sessions; the schedule alone when they cannot be read. */
  private readonly changes = signal<SessionChange[]>([]);

  /** Active groups meeting today, in order of their start time; cancelled sessions are marked. */
  protected readonly todayGroups = computed(() =>
    (this.groupList() ?? [])
      .flatMap((group) =>
        sessionsOn(group, this.today, this.changes()).map((slot) => ({ group, slot })),
      )
      .sort((a, b) => a.slot.startTime.localeCompare(b.slot.startTime)),
  );

  ngOnInit(): void {
    this.studentsApi
      .list({ pageSize: 1 })
      .subscribe({ next: (page) => this.students.set(page.total), error: () => undefined });
    this.groupsApi.list().subscribe({
      next: (list) => {
        this.groups.set(list.length);
        this.groupList.set(list);
      },
      error: () => this.groupList.set([]),
    });
    this.changesApi
      .list(this.today, this.today)
      .subscribe({ next: (changes) => this.changes.set(changes), error: () => undefined });
    this.teachersApi
      .list()
      .subscribe({ next: (list) => this.teachers.set(list.length), error: () => undefined });
    if (this.showMoney()) {
      this.loadMoney();
    }
  }

  /** Each figure from the page it links to; one that fails shows a dash. */
  private loadMoney(): void {
    this.billing.daily().subscribe({
      next: (day) => this.receivedToday.set(day.receivedPiasters),
      error: () => undefined,
    });
    this.billing.charges({ month: this.today.slice(0, 7), pageSize: 1 }).subscribe({
      next: (page) => this.monthRemaining.set(page.summary.remainingPiasters),
      error: () => undefined,
    });
    this.billing.aging().subscribe({
      // Age 0 is this month; the rest is owed from earlier months.
      next: (aging) =>
        this.overdueEarlier.set(
          aging.buckets.filter((b) => b.age > 0).reduce((sum, b) => sum + b.amountPiasters, 0),
        ),
      error: () => undefined,
    });
  }

  protected amount(piasters: number | null): string {
    return piasters === null ? '—' : formatMoney(piasters);
  }

  protected time(value: Schedule['startTime']): string {
    return formatTime(value);
  }
}
