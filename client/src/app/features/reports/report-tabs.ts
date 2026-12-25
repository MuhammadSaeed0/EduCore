import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { Permission } from '../../core/permissions';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';

/**
 * Links between the report pages. The money reports need billing: the monthly and profit
 * reports are for managers when their feature is on, closing months is for managers. The
 * absence report needs attendance only.
 */
@Component({
  selector: 'app-report-tabs',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <nav class="tabs" aria-label="التقارير">
      @if (centres.hasFeature(billing)) {
        <a routerLink="/reports/overdue" routerLinkActive="active">المتأخرات</a>
        <a routerLink="/reports/reminders" routerLinkActive="active">التذكيرات</a>
        <a routerLink="/reports/daily" routerLinkActive="active">خزنة اليوم</a>
        @if (auth.can(permission.financeReports) && centres.hasFeature(monthly)) {
          <a routerLink="/reports/monthly" routerLinkActive="active">التقرير الشهري</a>
        }
        @if (auth.can(permission.financeReports) && centres.hasFeature(expenses)) {
          <a routerLink="/reports/profit" routerLinkActive="active">صافي الربح</a>
        }
        @if (auth.isManager()) {
          <a routerLink="/reports/books" routerLinkActive="active">إقفال الشهور</a>
        }
      }
      @if (centres.hasFeature(attendance)) {
        <a routerLink="/reports/absences" routerLinkActive="active">الغياب</a>
      }
    </nav>
  `,
})
export class ReportTabsComponent {
  protected readonly auth = inject(AuthService);
  protected readonly permission = Permission;
  protected readonly centres = inject(CentreService);
  protected readonly billing = Feature.billing;
  protected readonly attendance = Feature.attendance;
  protected readonly monthly = Feature.monthlyReport;
  protected readonly expenses = Feature.expenses;
}
