import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { map } from 'rxjs';
import { AuthService } from './auth.service';

/** Sends visitors who are not signed in to the sign-in page. A convenience only: the API enforces access. */
export const authGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthService)
    .session()
    .pipe(map((user) => (user ? true : router.createUrlTree(['/login']))));
};

/** Keeps signed-in users away from the sign-in page. */
export const guestGuard: CanActivateFn = () => {
  const router = inject(Router);
  return inject(AuthService)
    .session()
    .pipe(map((user) => (user ? router.createUrlTree(['/']) : true)));
};
