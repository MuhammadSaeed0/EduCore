import { Component, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '../core/auth.service';
import { CentreService } from '../core/centre.service';
import { Feature } from '../core/features';
import { ConfirmDialogComponent } from '../shared/confirm';
import { roleName } from '../shared/format';
import { platformTitle } from '../core/site';
import { centreInitial } from '../core/branding';

interface NavItem {
  path: string;
  label: string;
  managerOnly: boolean;
  exact: boolean;
  /** Shown only when this feature is on. */
  feature?: string;
}

const platformNavItems: NavItem[] = [
  { path: '/centres', label: 'السناتر', managerOnly: false, exact: false },
];

const navItems: NavItem[] = [
  { path: '/', label: 'الرئيسية', managerOnly: false, exact: true },
  { path: '/students', label: 'الطلاب', managerOnly: false, exact: false },
  { path: '/groups', label: 'المجموعات', managerOnly: false, exact: false },
  { path: '/teachers', label: 'المدرسون', managerOnly: false, exact: false },
  {
    path: '/charges',
    label: 'الاشتراكات',
    managerOnly: false,
    exact: false,
    feature: Feature.billing,
  },
  {
    path: '/payments',
    label: 'المدفوعات',
    managerOnly: false,
    exact: false,
    feature: Feature.billing,
  },
  {
    path: '/reports',
    label: 'التقارير',
    managerOnly: false,
    exact: false,
    feature: Feature.billing,
  },
  {
    path: '/exams',
    label: 'الامتحانات',
    managerOnly: false,
    exact: false,
    feature: Feature.exams,
  },
  {
    path: '/payroll',
    label: 'مرتبات المدرسين',
    managerOnly: true,
    exact: false,
    feature: Feature.teacherPayroll,
  },
  {
    path: '/expenses',
    label: 'المصروفات',
    managerOnly: true,
    exact: false,
    feature: Feature.expenses,
  },
  { path: '/staff', label: 'الحسابات', managerOnly: true, exact: false },
  { path: '/audit', label: 'سجل العمليات', managerOnly: true, exact: false },
  { path: '/settings', label: 'الإعدادات', managerOnly: true, exact: false },
];

/** Frame of the signed-in app: centre name, navigation, user and sign-out. */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ConfirmDialogComponent],
  template: `
    <header class="topbar">
      <button
        type="button"
        class="menu-toggle quiet"
        [attr.aria-expanded]="menuOpen()"
        aria-controls="main-nav"
        (click)="menuOpen.set(!menuOpen())"
      >
        القائمة
      </button>
      <span class="brand">
        @if (!centres.isPlatform() && centres.centre()?.branding?.logoUrl; as logo) {
          <img class="logo" [src]="logo" alt="" />
        } @else if (!centres.isPlatform()) {
          <span class="brand-mark" aria-hidden="true">{{ initial() }}</span>
        }
        <span class="brand-name">{{ title() }}</span>
      </span>
      @if (auth.user(); as user) {
        <span class="who">{{ user.fullName }} · {{ roles(user.roles) }}</span>
      }
      <span class="account">
        <a routerLink="/password" class="button quiet">تغيير كلمة المرور</a>
        <button type="button" class="quiet" (click)="logout()">تسجيل الخروج</button>
      </span>
    </header>

    <div class="layout" [class.topnav]="topNav()">
      <nav id="main-nav" class="sidenav" [class.open]="menuOpen()" aria-label="القائمة الرئيسية">
        <ul>
          @for (item of items(); track item.path) {
            <li>
              <a
                [routerLink]="item.path"
                routerLinkActive="active"
                [routerLinkActiveOptions]="{ exact: item.exact }"
                (click)="menuOpen.set(false)"
                >{{ item.label }}</a
              >
            </li>
          }
        </ul>
      </nav>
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

  protected readonly menuOpen = signal(false);
  protected readonly platformTitle = platformTitle;

  protected title(): string {
    return (this.centres.isPlatform() ? platformTitle : this.centres.centre()?.name) ?? '';
  }

  protected initial(): string {
    return centreInitial(this.centres.centre()?.name ?? '');
  }

  /** Top navigation instead of the sidebar (the centre's layout; never on the platform site). */
  protected topNav(): boolean {
    return !this.centres.isPlatform() && this.centres.centre()?.branding?.layout === 2;
  }

  protected items(): NavItem[] {
    if (this.centres.isPlatform()) {
      return platformNavItems;
    }
    const manager = this.auth.isManager();
    return navItems.filter(
      (item) =>
        (manager || !item.managerOnly) && (!item.feature || this.centres.hasFeature(item.feature)),
    );
  }

  protected roles(roles: string[]): string {
    return roles.map(roleName).join('، ');
  }

  logout(): void {
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }
}
