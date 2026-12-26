import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { CentreService } from '../core/centre.service';
import { Feature } from '../core/features';
import { Permission, PermissionKey } from '../core/permissions';
import { ConfirmDialogComponent } from '../shared/confirm';
import { platformLevelName, roleName } from '../shared/format';
import { platformTitle } from '../core/site';
import { AlertBellComponent } from './alert-bell';
import { centreInitial } from '../core/branding';
import { IconComponent, IconName } from '../shared/icon';
import { ThemeService } from '../core/theme.service';
import { PlatformBrandingService } from '../core/platform-branding.service';

interface NavItem {
  path: string;
  icon: IconName;
  label: string;
  managerOnly: boolean;
  exact: boolean;
  /** Shown only when this feature is on (or any of these). */
  feature?: string | string[];
  /** Shown only to managers and to employees given this permission. */
  permission?: PermissionKey;
  /** Platform accounts with full access only; the others see it disabled with the reason. */
  superAdminOnly?: boolean;
}

const platformNavItems: NavItem[] = [
  { path: '/centres', icon: 'centres', label: 'السناتر', managerOnly: false, exact: false },
  {
    path: '/billing',
    icon: 'payments',
    label: 'اشتراكات السناتر',
    managerOnly: false,
    exact: false,
  },
  {
    path: '/accounts',
    icon: 'staff',
    label: 'حسابات المنصة',
    managerOnly: false,
    exact: false,
    superAdminOnly: true,
  },
  {
    path: '/offline',
    icon: 'key',
    label: 'النسخة الأوفلاين',
    managerOnly: false,
    exact: false,
    superAdminOnly: true,
  },
  {
    path: '/platform-settings',
    icon: 'settings',
    label: 'إعدادات المنصة',
    managerOnly: false,
    exact: false,
    superAdminOnly: true,
  },
];

/** Why an operator or a view-only account cannot open the platform's settings and accounts. */
const superAdminReason = 'تحتاج صلاحية كاملة';

const navItems: NavItem[] = [
  { path: '/', icon: 'home', label: 'الرئيسية', managerOnly: false, exact: true },
  { path: '/students', icon: 'students', label: 'الطلاب', managerOnly: false, exact: false },
  { path: '/groups', icon: 'groups', label: 'المجموعات', managerOnly: false, exact: false },
  {
    path: '/attendance/scan',
    icon: 'scan',
    label: 'الحضور بالكارت',
    managerOnly: false,
    exact: false,
    feature: Feature.attendance,
    permission: Permission.attendance,
  },
  {
    path: '/timetable',
    icon: 'timetable',
    label: 'الجدول الأسبوعي',
    managerOnly: false,
    exact: false,
  },
  { path: '/teachers', icon: 'teacher', label: 'المدرسون', managerOnly: false, exact: false },
  {
    path: '/charges',
    icon: 'charges',
    label: 'الاشتراكات',
    managerOnly: false,
    exact: false,
    feature: Feature.billing,
  },
  {
    path: '/payments',
    icon: 'payments',
    label: 'المدفوعات',
    managerOnly: false,
    exact: false,
    feature: Feature.billing,
  },
  {
    path: '/reports',
    icon: 'reports',
    label: 'التقارير',
    managerOnly: false,
    exact: false,
    // Billing reports, and the absence report that needs only attendance.
    feature: [Feature.billing, Feature.attendance],
  },
  {
    path: '/exams',
    icon: 'exams',
    label: 'الامتحانات',
    managerOnly: false,
    exact: false,
    feature: Feature.exams,
  },
  {
    path: '/payroll',
    icon: 'payroll',
    label: 'مرتبات المدرسين',
    managerOnly: true,
    exact: false,
    feature: Feature.teacherPayroll,
  },
  {
    path: '/expenses',
    icon: 'expenses',
    label: 'المصروفات',
    managerOnly: false,
    exact: false,
    feature: Feature.expenses,
    permission: Permission.expenses,
  },
  { path: '/staff', icon: 'staff', label: 'الحسابات', managerOnly: true, exact: false },
  {
    path: '/audit',
    icon: 'audit',
    label: 'سجل العمليات',
    managerOnly: false,
    feature: Feature.auditLog,
    permission: Permission.auditLog,
    exact: false,
  },
  { path: '/settings', icon: 'settings', label: 'الإعدادات', managerOnly: true, exact: false },
];

/** A teacher's own account: their groups, attendance and marks, and their own pay. */
const teacherNavItems: NavItem[] = [
  { path: '/groups', icon: 'groups', label: 'مجموعاتي', managerOnly: false, exact: false },
  { path: '/timetable', icon: 'timetable', label: 'الجدول', managerOnly: false, exact: false },
  {
    path: '/attendance',
    icon: 'check',
    label: 'الحضور',
    managerOnly: false,
    exact: false,
    feature: Feature.attendance,
  },
  {
    path: '/exams',
    icon: 'exams',
    label: 'الامتحانات',
    managerOnly: false,
    exact: false,
    feature: Feature.exams,
  },
  {
    path: '/my-pay',
    icon: 'payroll',
    label: 'مستحقاتي',
    managerOnly: false,
    exact: false,
    feature: Feature.teacherPayroll,
  },
];

/** Frame of the signed-in app: centre name, navigation, user and sign-out. */
@Component({
  selector: 'app-shell',
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    AlertBellComponent,
    ConfirmDialogComponent,
    IconComponent,
  ],
  template: `
    <div class="layout" [class.topnav]="topNav()">
      <header class="sidebar">
        <div class="brand">
          @if (logoUrl(); as logo) {
            <img class="logo" [src]="logo" alt="" />
          } @else if (!centres.isPlatform()) {
            <span class="brand-mark" aria-hidden="true">{{ initial() }}</span>
          }
          <span class="brand-text">
            <span class="brand-name">{{ title() }}</span>
            <small>{{
              centres.isPlatform() ? 'كل السناتر على المنصة' : 'نظام إدارة السنتر'
            }}</small>
          </span>
          @if (hasAlerts()) {
            <app-alert-bell />
          }
        </div>

        <nav
          id="main-nav"
          class="sidenav"
          aria-label="القائمة الرئيسية"
          [class.more-open]="moreOpen()"
        >
          <ul>
            @for (item of items(); track item.path; let i = $index) {
              <li [class.extra]="i >= phoneSlots && items().length > phoneSlots + 1">
                @if (item.superAdminOnly && !auth.isPlatformSuperAdmin()) {
                  <span
                    class="nav-disabled"
                    role="link"
                    aria-disabled="true"
                    [attr.title]="superAdminReason"
                    ><app-icon [name]="item.icon" /><span
                      >{{ item.label
                      }}<small class="nav-reason">{{ superAdminReason }}</small></span
                    ></span
                  >
                } @else {
                  <a
                    [routerLink]="item.path"
                    routerLinkActive="active"
                    [routerLinkActiveOptions]="{ exact: item.exact }"
                    (click)="moreOpen.set(false)"
                    ><app-icon [name]="item.icon" /><span>{{ item.label }}</span></a
                  >
                }
              </li>
            }
            @if (items().length > phoneSlots + 1) {
              <li class="more-item">
                <button
                  type="button"
                  class="more-toggle"
                  [attr.aria-expanded]="moreOpen()"
                  (click)="moreOpen.set(!moreOpen())"
                >
                  <app-icon name="more" /><span>المزيد</span>
                </button>
              </li>
            }
          </ul>
        </nav>

        <div class="account">
          @if (auth.user(); as user) {
            <span class="who">
              <span class="who-name">{{ user.fullName }}</span>
              <small>{{
                user.platformLevel ? platformLevelName(user.platformLevel) : roles(user.roles)
              }}</small>
            </span>
          }
          <a routerLink="/password" class="button quiet" title="تغيير كلمة المرور"
            ><app-icon name="key" /><span class="label">تغيير كلمة المرور</span></a
          >
          <button type="button" class="quiet" title="تسجيل الخروج" (click)="logout()">
            <app-icon name="logout" /><span class="label">تسجيل الخروج</span>
          </button>
        </div>
      </header>

      <main class="content">
        <router-outlet />
      </main>
    </div>

    <app-confirm-dialog />
  `,
})
export class ShellComponent {
  protected readonly auth = inject(AuthService);
  protected readonly centres = inject(CentreService);
  private readonly router = inject(Router);
  private readonly theme = inject(ThemeService);
  private readonly platformLook = inject(PlatformBrandingService);

  protected readonly platformTitle = platformTitle;
  protected readonly superAdminReason = superAdminReason;
  protected readonly platformLevelName = platformLevelName;

  protected title(): string {
    return (this.centres.isPlatform() ? platformTitle : this.centres.centre()?.name) ?? '';
  }

  /** The centre's logo, or on the platform site the platform's own. */
  protected logoUrl(): string | null {
    return (
      (this.centres.isPlatform()
        ? this.platformLook.look()?.logoUrl
        : this.centres.centre()?.branding?.logoUrl) ?? null
    );
  }

  protected initial(): string {
    return centreInitial(this.centres.centre()?.name ?? '');
  }

  /** The bell is for the centre's own staff: neither its teachers nor the platform. */
  protected hasAlerts(): boolean {
    return (
      !this.centres.isPlatform() &&
      !this.auth.isTeacher() &&
      this.centres.hasFeature(Feature.alerts)
    );
  }

  /**
   * Top navigation instead of the sidebar: the centre's layout, or a theme laid out that way.
   * Never on the platform site.
   */
  protected topNav(): boolean {
    if (this.centres.isPlatform()) {
      return false;
    }
    return this.theme.topNav() || this.centres.centre()?.branding?.layout === 2;
  }

  /** On phones the bar shows this many pages; the rest open from «المزيد». */
  protected readonly phoneSlots = 4;
  protected readonly moreOpen = signal(false);

  protected items(): NavItem[] {
    if (this.centres.isPlatform()) {
      return platformNavItems;
    }
    const hasFeature = (item: NavItem) =>
      !item.feature || [item.feature].flat().some((f) => this.centres.hasFeature(f));
    if (this.auth.isTeacher()) {
      return this.centres.hasFeature(Feature.teacherAccounts)
        ? teacherNavItems.filter(hasFeature)
        : [];
    }
    const manager = this.auth.isManager();
    return navItems.filter(
      (item) =>
        (manager || !item.managerOnly) &&
        (!item.permission || this.auth.can(item.permission)) &&
        hasFeature(item),
    );
  }

  protected roles(roles: string[]): string {
    return roles.map(roleName).join('، ');
  }

  logout(): void {
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }
}
