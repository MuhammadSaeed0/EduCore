import { Component } from '@angular/core';
import { AuditTrailComponent } from '../../shared/audit-trail';

/** The centre's audit trail (managers). */
@Component({
  selector: 'app-audit-page',
  imports: [AuditTrailComponent],
  template: `
    <h1>سجل العمليات</h1>
    <p class="muted">كل العمليات المالية والتغييرات المهمة في السنتر، ومن قام بها ومتى.</p>
    <app-audit-trail />
  `,
})
export class AuditPage {}
