import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { AuthService } from './auth.service';

/**
 * When the API says the session has ended (401), forget the user and go to the sign-in page.
 * When it refuses for a permission (403 `permission_denied`), a manager has changed this account's
 * permissions: read the session again so the menu and buttons follow.
 * When it refuses because the password in use is temporary (403 `must_change_password`), go to the
 * page where the person chooses their own.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const router = inject(Router);

  return next(req).pipe(
    catchError((error: unknown) => {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        req.url.startsWith('/api/') &&
        !req.url.startsWith('/api/auth/')
      ) {
        auth.signedOut();
        void router.navigateByUrl('/login');
      }
      if (
        error instanceof HttpErrorResponse &&
        error.status === 403 &&
        (error.error as { code?: string } | null)?.code === 'permission_denied'
      ) {
        auth.refresh();
      }
      if (
        error instanceof HttpErrorResponse &&
        error.status === 403 &&
        (error.error as { code?: string } | null)?.code === 'must_change_password'
      ) {
        auth.setMustChangePassword(true);
        void router.navigateByUrl('/new-password');
      }
      return throwError(() => error);
    }),
  );
};
