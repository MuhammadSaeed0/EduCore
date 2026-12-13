import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { AuthService } from '../../core/auth.service';

/** Links between the report pages; the monthly report is for managers only. */
@Component({
  selector: 'app-report-tabs',
  imports: [RouterLink, RouterLinkActive],
  template: `
    <nav class="tabs" aria-label="التقارير">
      <a routerLink="/reports/overdue" routerLinkActive="active">المتأخرات</a>
      @if (auth.isManager()) {
        <a routerLink="/reports/monthly" routerLinkActive="active">التقرير الشهري</a>
      }
    </nav>
  `,
})
export class ReportTabsComponent {
  protected readonly auth = inject(AuthService);
}
