import { inject } from '@angular/core';
import { CanActivateFn, CanMatchFn, Router } from '@angular/router';
import { map } from 'rxjs';
import { AuthService } from './auth.service';
import { PermissionKey } from './permissions';

/**
 * Sends visitors who are not signed in to the sign-in page, and whoever signed in with a temporary
 * password to choose their own. A convenience only: the API enforces both.
 */
export const authGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthService)
    .session()
    .pipe(
      map((user) =>
        !user
          ? router.createUrlTree(['/login'])
          : user.mustChangePassword
            ? router.createUrlTree(['/new-password'])
            : true,
      ),
    );
};

/** Only for someone who signed in with a temporary password: the page where they choose their own. */
export const newPasswordGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthService)
    .session()
    .pipe(
      map((user) =>
        user?.mustChangePassword ? true : router.createUrlTree([user ? '/' : '/login']),
      ),
    );
};

/** Keeps signed-in users away from the sign-in page. */
export const guestGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthService)
    .session()
    .pipe(map((user) => (user ? router.createUrlTree(['/']) : true)));
};

/** Platform super admins only (the platform's own settings). Operators go back to the centres. */
export const platformSuperAdminGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthService)
    .session()
    .pipe(
      map((user) =>
        user?.roles.includes('PlatformSuperAdmin') ? true : router.createUrlTree(['/centres']),
      ),
    );
};

/**
 * Platform accounts that may change things: view-only accounts go back to the centres (e.g. from
 * the new-centre form). A convenience only: the API refuses their changes anyway.
 */
export const platformEditorGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthService)
    .session()
    .pipe(
      map((user) =>
        user && !user.roles.includes('PlatformViewer') ? true : router.createUrlTree(['/centres']),
      ),
    );
};

/** Managers only. Employees are sent to the home page; the API refuses them anyway. */
export const managerGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthService)
    .session()
    .pipe(map((user) => (user?.roles.includes('Manager') ? true : router.createUrlTree(['/']))));
};

/** Managers, and employees given this permission. Others are sent to the home page; the API refuses them anyway. */
export function permissionGuard(permission: PermissionKey): CanActivateFn {
  return () => {
    const router = inject(Router);
    const auth = inject(AuthService);
    return auth
      .session()
      .pipe(map(() => (auth.can(permission) ? true : router.createUrlTree(['/']))));
  };
}

/**
 * Matches the teacher's own routes for a teacher's account (on a centre's site). Anyone else
 * falls through to the staff routes. A convenience only: the API checks every request.
 */
export const teacherMatch: CanMatchFn = () =>
  inject(AuthService)
    .session()
    .pipe(map((user) => user?.roles.includes('Teacher') ?? false));
