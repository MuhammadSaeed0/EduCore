import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { map } from 'rxjs';
import { CentreService } from '../../core/centre.service';
import { Feature } from '../../core/features';

/**
 * "/reports" opens the first report the centre has: who owes money when billing is on, else
 * the month's absences (a centre taking attendance without billing).
 */
export const reportsStartGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(CentreService)
    .current()
    .pipe(
      map((lookup) =>
        router.createUrlTree([
          lookup.kind === 'ok' && !lookup.centre.features.includes(Feature.billing)
            ? '/reports/absences'
            : '/reports/overdue',
        ]),
      ),
    );
};
