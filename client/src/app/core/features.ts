import { inject } from '@angular/core';
import { CanActivateFn, RedirectCommand, Router } from '@angular/router';
import { map } from 'rxjs';
import { CentreService } from './centre.service';

/** Feature keys, as defined by the server. */
export const Feature = {
  attendance: 'attendance',
  billing: 'billing',
  monthlyReport: 'monthly_report',
  exams: 'exams',
  expenses: 'expenses',
  teacherPayroll: 'teacher_payroll',
  auditLog: 'audit_log',
  advancedBranding: 'advanced_branding',
  themeSwitcher: 'theme_switcher',
} as const;

export const featureNames: Record<string, string> = {
  attendance: 'الحضور والغياب',
  billing: 'الاشتراكات والمدفوعات',
  monthly_report: 'التقرير الشهري',
  exams: 'الامتحانات والنتائج',
  expenses: 'المصروفات',
  teacher_payroll: 'مرتبات المدرسين',
  audit_log: 'سجل العمليات',
  advanced_branding: 'تخصيص الشكل المتقدم',
  theme_switcher: 'تبديل التصميم',
};

/** The screen that says a feature is off; shown under the address that was asked for. */
export const unavailableUrl = '/unavailable';

/**
 * Opens a route only when all the features are on for this centre; otherwise shows that the
 * feature is not in the plan, keeping the address. Goes home when the centre cannot be read.
 * Waits for the centre to load on a fresh page. A convenience only: the API enforces features.
 */
export function featureGuard(...keys: string[]): CanActivateFn {
  return (_route, state) => {
    const router = inject(Router);
    const centres = inject(CentreService);
    return centres.current().pipe(
      map((lookup) => {
        if (lookup.kind !== 'ok') {
          return router.createUrlTree(['/']);
        }
        if (keys.every((key) => lookup.centre.features.includes(key))) {
          return true;
        }
        // Says so in place: the address bar keeps the screen that was asked for.
        return new RedirectCommand(router.parseUrl(unavailableUrl), { browserUrl: state.url });
      }),
    );
  };
}
