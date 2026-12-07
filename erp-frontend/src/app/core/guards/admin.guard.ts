import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from '../services/auth.service';

/**
 * Restricts the /admin area to the Admin role (Stage 25 Step 5). The API
 * enforces the same rule with [Authorize(Roles = "Admin")]; this guard only
 * keeps the lazy chunk and the UI away from Manager/WarehouseWorker.
 *
 * Anonymous users never reach it through the router (the parent AppLayout
 * route runs authGuard first), but the explicit branch keeps the guard safe if
 * it is ever mounted outside that tree.
 */
export const adminGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);

  if (!auth.isAuthenticated()) {
    return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  }

  // The role is the one returned with the login response (derived from the JWT
  // payload) and persisted in AuthService, so no client-side token parsing.
  return auth.currentUser()?.role === 'Admin'
    ? true
    : router.createUrlTree(['/dashboard']);
};
