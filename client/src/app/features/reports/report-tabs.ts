import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';

/**
 * Links between the report pages (all need billing). The monthly and profit reports are for
 * managers when their feature is on; closing months is for managers.
 */
@Component({
  selector: 'app-report-tabs',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <nav class="tabs" aria-label="التقارير">
      <a routerLink="/reports/overdue" routerLinkActive="active">المتأخرات</a>
      <a routerLink="/reports/daily" routerLinkActive="active">خزنة اليوم</a>
      @if (auth.isManager() && centres.hasFeature(monthly)) {
        <a routerLink="/reports/monthly" routerLinkActive="active">التقرير الشهري</a>
      }
      @if (auth.isManager() && centres.hasFeature(expenses)) {
        <a routerLink="/reports/profit" routerLinkActive="active">صافي الربح</a>
      }
      @if (auth.isManager()) {
        <a routerLink="/reports/books" routerLinkActive="active">إقفال الشهور</a>
      }
    </nav>
  `,
})
export class ReportTabsComponent {
  protected readonly auth = inject(AuthService);
  protected readonly centres = inject(CentreService);
  protected readonly monthly = Feature.monthlyReport;
  protected readonly expenses = Feature.expenses;
}
