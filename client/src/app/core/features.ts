import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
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

/**
 * Opens a route only when all the features are on for this centre; otherwise goes home.
 * Waits for the centre to load on a fresh page. A convenience only: the API enforces features.
 */
export function featureGuard(...keys: string[]): CanActivateFn {
  return () => {
    const router = inject(Router);
    const centres = inject(CentreService);
    return centres
      .current()
      .pipe(
        map((lookup) =>
          lookup.kind === 'ok' && keys.every((key) => lookup.centre.features.includes(key))
            ? true
            : router.createUrlTree(['/']),
        ),
      );
  };
}
