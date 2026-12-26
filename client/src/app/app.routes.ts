import { Routes } from '@angular/router';
import {
  authGuard,
  guestGuard,
  managerGuard,
  newPasswordGuard,
  permissionGuard,
  platformEditorGuard,
  platformSuperAdminGuard,
  teacherMatch,
} from './core/auth.guard';
import { Permission } from './core/permissions';
import { Feature, featureGuard } from './core/features';
import { siteMatch } from './core/site';
import { unsavedChangesGuard } from './shared/unsaved-changes';
import { reportsStartGuard } from './features/reports/reports-start.guard';

const notFoundPage = () => import('./pages/not-found/not-found.page').then((m) => m.NotFoundPage);
const passwordPage = () => import('./pages/password/password.page').then((m) => m.PasswordPage);

export const routes: Routes = [
  {
    path: 'login',
    canActivate: [guestGuard],
    loadComponent: () => import('./pages/login/login.page').then((m) => m.LoginPage),
  },
  {
    path: 'new-password',
    canActivate: [newPasswordGuard],
    loadComponent: () =>
      import('./pages/new-password/new-password.page').then((m) => m.NewPasswordPage),
  },
  {
    // A student's monthly report from the link sent to the guardian: no sign-in, outside the site.
    path: 'r/:token',
    loadComponent: () =>
      import('./pages/shared-report/shared-report.page').then((m) => m.SharedReportPage),
  },
  {
    // The platform administration site (platform hosts only).
    path: '',
    canMatch: [siteMatch('platform')],
    canActivate: [authGuard],
    loadComponent: () => import('./layout/shell').then((m) => m.ShellComponent),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'centres' },
      {
        path: 'centres',
        loadComponent: () =>
          import('./features/platform/centres.page').then((m) => m.PlatformCentresPage),
      },
      {
        path: 'centres/new',
        canActivate: [platformEditorGuard],
        loadComponent: () =>
          import('./features/platform/centre-new.page').then((m) => m.PlatformCentreNewPage),
      },
      {
        path: 'centres/:id',
        canDeactivate: [unsavedChangesGuard],
        // The page's tabs live in `?tab=`: ask before a tab change drops unsaved edits too.
        runGuardsAndResolvers: 'paramsOrQueryParamsChange',
        loadComponent: () =>
          import('./features/platform/centre-detail.page').then((m) => m.PlatformCentreDetailPage),
      },
      {
        path: 'centres/:id/payments/:paymentId',
        loadComponent: () =>
          import('./features/platform/centre-receipt.page').then((m) => m.CentreReceiptPage),
      },
      {
        path: 'billing',
        loadComponent: () =>
          import('./features/platform/billing.page').then((m) => m.PlatformBillingPage),
      },
      {
        path: 'platform-settings',
        canActivate: [platformSuperAdminGuard],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () =>
          import('./features/platform/platform-settings.page').then((m) => m.PlatformSettingsPage),
      },
      {
        path: 'accounts',
        canActivate: [platformSuperAdminGuard],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () =>
          import('./features/platform/accounts.page').then((m) => m.PlatformAccountsPage),
      },
      {
        path: 'offline',
        canActivate: [platformSuperAdminGuard],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => import('./features/platform/offline.page').then((m) => m.OfflinePage),
      },
      { path: 'password', loadComponent: passwordPage },
      // Any other address: a "not found" screen that keeps the address. Last on this site.
      { path: '**', loadComponent: notFoundPage },
    ],
  },
  {
    // A teacher's own account on a centre's site: their groups only, through /api/teacher.
    // Same addresses as the staff screens it shares (attendance sheet, exams, timetable).
    path: '',
    canMatch: [siteMatch('centre'), teacherMatch],
    canActivate: [authGuard],
    loadComponent: () => import('./layout/shell').then((m) => m.ShellComponent),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'groups' },
      {
        path: '',
        canActivateChild: [featureGuard(Feature.teacherAccounts)],
        children: [
          {
            path: 'groups',
            loadComponent: () =>
              import('./features/teaching/my-groups.page').then((m) => m.MyGroupsPage),
          },
          {
            path: 'groups/:id',
            loadComponent: () =>
              import('./features/teaching/my-group.page').then((m) => m.MyGroupPage),
          },
          {
            path: 'groups/:id/students/:studentId',
            loadComponent: () =>
              import('./features/teaching/my-student.page').then((m) => m.MyStudentPage),
          },
          {
            path: 'groups/:id/attendance/:date',
            canActivate: [featureGuard(Feature.attendance)],
            canDeactivate: [unsavedChangesGuard],
            loadComponent: () =>
              import('./features/attendance/attendance.page').then((m) => m.AttendancePage),
          },
          {
            path: 'attendance',
            canActivate: [featureGuard(Feature.attendance)],
            loadComponent: () => import('./features/teaching/my-day.page').then((m) => m.MyDayPage),
          },
          {
            path: 'timetable',
            loadComponent: () =>
              import('./features/timetable/timetable.page').then((m) => m.TimetablePage),
          },
          {
            path: 'exams',
            canActivate: [featureGuard(Feature.exams)],
            loadComponent: () => import('./features/exams/exams.page').then((m) => m.ExamsPage),
          },
          {
            path: 'exams/:id',
            canActivate: [featureGuard(Feature.exams)],
            canDeactivate: [unsavedChangesGuard],
            loadComponent: () =>
              import('./features/exams/exam-sheet.page').then((m) => m.ExamSheetPage),
          },
          {
            path: 'my-pay',
            canActivate: [featureGuard(Feature.teacherPayroll)],
            loadComponent: () => import('./features/teaching/my-pay.page').then((m) => m.MyPayPage),
          },
        ],
      },
      { path: 'password', loadComponent: passwordPage },
      { path: 'unavailable', data: { reason: 'feature' }, loadComponent: notFoundPage },
      // Any other address, staff screens included: "not found", keeping the address.
      { path: '**', loadComponent: notFoundPage },
    ],
  },
  {
    // A centre's site.
    path: '',
    canMatch: [siteMatch('centre')],
    canActivate: [authGuard],
    loadComponent: () => import('./layout/shell').then((m) => m.ShellComponent),
    children: [
      {
        path: '',
        pathMatch: 'full',
        loadComponent: () => import('./pages/home/home.page').then((m) => m.HomePage),
      },
      { path: 'password', loadComponent: passwordPage },
      {
        path: 'teachers',
        loadComponent: () =>
          import('./features/teachers/teachers.page').then((m) => m.TeachersPage),
      },
      {
        path: 'students',
        loadComponent: () =>
          import('./features/students/students.page').then((m) => m.StudentsPage),
      },
      {
        path: 'students/new',
        canActivate: [permissionGuard(Permission.students)],
        loadComponent: () =>
          import('./features/students/student-form.page').then((m) => m.StudentFormPage),
      },
      {
        path: 'students/import',
        canActivate: [managerGuard],
        loadComponent: () =>
          import('./features/students/student-import.page').then((m) => m.StudentImportPage),
      },
      {
        path: 'students/:id',
        loadComponent: () =>
          import('./features/students/student-detail.page').then((m) => m.StudentDetailPage),
      },
      {
        path: 'students/:id/statement',
        canActivate: [featureGuard(Feature.billing)],
        loadComponent: () =>
          import('./features/billing/family-statement.page').then((m) => m.FamilyStatementPage),
      },
      {
        path: 'students/:id/report',
        loadComponent: () =>
          import('./features/students/student-report.page').then((m) => m.StudentReportPage),
      },
      {
        path: 'students/:id/cards',
        canActivate: [featureGuard(Feature.attendance)],
        data: { cards: 'student' },
        loadComponent: () =>
          import('./features/attendance/student-cards.page').then((m) => m.StudentCardsPage),
      },
      {
        path: 'students/:id/edit',
        canActivate: [permissionGuard(Permission.students)],
        loadComponent: () =>
          import('./features/students/student-form.page').then((m) => m.StudentFormPage),
      },
      {
        path: 'groups',
        loadComponent: () => import('./features/groups/groups.page').then((m) => m.GroupsPage),
      },
      {
        path: 'timetable',
        loadComponent: () =>
          import('./features/timetable/timetable.page').then((m) => m.TimetablePage),
      },
      {
        path: 'groups/new',
        canActivate: [permissionGuard(Permission.groups)],
        loadComponent: () =>
          import('./features/groups/group-form.page').then((m) => m.GroupFormPage),
      },
      {
        path: 'groups/:id',
        loadComponent: () =>
          import('./features/groups/group-detail.page').then((m) => m.GroupDetailPage),
      },
      {
        path: 'groups/:id/edit',
        canActivate: [permissionGuard(Permission.groups)],
        loadComponent: () =>
          import('./features/groups/group-form.page').then((m) => m.GroupFormPage),
      },
      {
        path: 'groups/:id/cards',
        canActivate: [featureGuard(Feature.attendance)],
        data: { cards: 'group' },
        loadComponent: () =>
          import('./features/attendance/student-cards.page').then((m) => m.StudentCardsPage),
      },
      {
        path: 'attendance/scan',
        canActivate: [featureGuard(Feature.attendance), permissionGuard(Permission.attendance)],
        loadComponent: () => import('./features/attendance/scan.page').then((m) => m.ScanPage),
      },
      {
        path: 'groups/:id/attendance/:date',
        canActivate: [featureGuard(Feature.attendance)],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () =>
          import('./features/attendance/attendance.page').then((m) => m.AttendancePage),
      },
      {
        path: 'charges',
        canActivate: [featureGuard(Feature.billing)],
        loadComponent: () => import('./features/billing/charges.page').then((m) => m.ChargesPage),
      },
      {
        path: 'payments',
        canActivate: [featureGuard(Feature.billing)],
        loadComponent: () => import('./features/billing/payments.page').then((m) => m.PaymentsPage),
      },
      {
        path: 'payments/new',
        canActivate: [featureGuard(Feature.billing), permissionGuard(Permission.payments)],
        loadComponent: () =>
          import('./features/billing/payment-form.page').then((m) => m.PaymentFormPage),
      },
      {
        path: 'payments/:id',
        canActivate: [featureGuard(Feature.billing)],
        loadComponent: () => import('./features/billing/receipt.page').then((m) => m.ReceiptPage),
      },
      { path: 'reports', pathMatch: 'full', canActivate: [reportsStartGuard], children: [] },
      {
        path: 'reports/absences',
        canActivate: [featureGuard(Feature.attendance)],
        loadComponent: () => import('./features/reports/absences.page').then((m) => m.AbsencesPage),
      },
      {
        path: 'reports/overdue',
        canActivate: [featureGuard(Feature.billing)],
        loadComponent: () => import('./features/reports/overdue.page').then((m) => m.OverduePage),
      },
      {
        path: 'reports/reminders',
        canActivate: [featureGuard(Feature.billing)],
        loadComponent: () =>
          import('./features/reports/reminders.page').then((m) => m.RemindersPage),
      },
      {
        path: 'reports/daily',
        canActivate: [featureGuard(Feature.billing)],
        loadComponent: () =>
          import('./features/reports/daily-cash.page').then((m) => m.DailyCashPage),
      },
      {
        path: 'reports/monthly',
        canActivate: [
          permissionGuard(Permission.financeReports),
          featureGuard(Feature.billing, Feature.monthlyReport),
        ],
        loadComponent: () =>
          import('./features/reports/monthly-report.page').then((m) => m.MonthlyReportPage),
      },
      {
        path: 'reports/profit',
        canActivate: [permissionGuard(Permission.financeReports), featureGuard(Feature.expenses)],
        loadComponent: () =>
          import('./features/reports/profit-report.page').then((m) => m.ProfitReportPage),
      },
      {
        path: 'reports/books',
        canActivate: [managerGuard, featureGuard(Feature.billing)],
        loadComponent: () => import('./features/reports/books.page').then((m) => m.BooksPage),
      },
      {
        path: 'payroll',
        canActivate: [managerGuard, featureGuard(Feature.teacherPayroll)],
        loadComponent: () => import('./features/payroll/payroll.page').then((m) => m.PayrollPage),
      },
      {
        path: 'exams',
        canActivate: [featureGuard(Feature.exams)],
        loadComponent: () => import('./features/exams/exams.page').then((m) => m.ExamsPage),
      },
      {
        path: 'exams/:id',
        canActivate: [featureGuard(Feature.exams)],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () =>
          import('./features/exams/exam-sheet.page').then((m) => m.ExamSheetPage),
      },
      {
        path: 'expenses',
        canActivate: [permissionGuard(Permission.expenses), featureGuard(Feature.expenses)],
        loadComponent: () =>
          import('./features/expenses/expenses.page').then((m) => m.ExpensesPage),
      },
      {
        path: 'audit',
        canActivate: [permissionGuard(Permission.auditLog), featureGuard(Feature.auditLog)],
        loadComponent: () => import('./features/audit/audit.page').then((m) => m.AuditPage),
      },
      {
        path: 'staff',
        canActivate: [managerGuard],
        loadComponent: () => import('./features/staff/staff.page').then((m) => m.StaffPage),
      },
      {
        path: 'settings',
        canActivate: [managerGuard],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () =>
          import('./features/settings/settings.page').then((m) => m.SettingsPage),
      },
      // Shown in place by featureGuard when a screen's feature is off.
      { path: 'unavailable', data: { reason: 'feature' }, loadComponent: notFoundPage },
      // Any other address: a "not found" screen that keeps the address. Last on this site.
      { path: '**', loadComponent: notFoundPage },
    ],
  },
  // Reached only when neither site matched.
  { path: '**', redirectTo: '' },
];
