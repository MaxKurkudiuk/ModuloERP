import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';

/**
 * Opposite of authGuard: keeps authenticated users away from public-only pages
 * (/login, /register). Honors ?returnUrl=... when it is a same-origin path,
 * otherwise lands on the dashboard.
 */
export const guestGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);

  if (!auth.isAuthenticated()) {
    return true;
  }

  const returnUrl = route.queryParams['returnUrl'];
  const target =
    typeof returnUrl === 'string' && returnUrl.startsWith('/') ? returnUrl : '/dashboard';
  return router.createUrlTree([target]);
};
