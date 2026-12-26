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
  teacherAccounts: 'teacher_accounts',
  reportLink: 'report_link',
  alerts: 'alerts',
  trend: 'trend',
  waitingList: 'waiting_list',
  centreLook: 'centre_look',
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
  teacher_accounts: 'حسابات المدرسين',
  report_link: 'رابط تقرير ولي الأمر',
  alerts: 'التنبيهات',
  trend: 'رسم آخر ستة أشهر',
  waiting_list: 'قوائم الانتظار',
  centre_look: 'ألوان السنتر وخطوطه وتصميماته',
};

/**
 * The screen that says a feature is off; shown under the address that was asked for, with the
 * missing features as `?feature=a,b`.
 */
export const unavailableUrl = '/unavailable';

/**
 * Opens a route only when all the features are on for this centre; otherwise shows that the
 * feature is off, keeping the address. Goes home when the centre cannot be read.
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
        const missing = keys.filter((key) => !lookup.centre.features.includes(key));
        if (missing.length === 0) {
          return true;
        }
        // Says so in place: the address bar keeps the screen that was asked for.
        const unavailable = router.createUrlTree([unavailableUrl], {
          queryParams: { feature: missing.join(',') },
        });
        return new RedirectCommand(unavailable, { browserUrl: state.url });
      }),
    );
  };
}
