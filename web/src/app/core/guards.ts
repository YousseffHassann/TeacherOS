import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

export const authGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (!auth.isAuthenticated())
    return router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
  // An account provisioned with a temporary password must set a new one before doing
  // anything else — keep it pinned to the settings page until the flag clears.
  if (auth.mustChangePassword() && !state.url.includes('/settings'))
    return router.createUrlTree([auth.settingsUrl()]);
  return true;
};

export const guestGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  return auth.isAuthenticated() ? router.createUrlTree([auth.homeUrl()]) : true;
};

/** Usage: { canActivate: [roleGuard], data: { roles: ['Teacher', 'CenterAdmin'] } }
 *  Users with the wrong role are sent to their own home, not an error page. */
export const roleGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const roles = (route.data['roles'] as string[] | undefined) ?? [];
  return roles.length === 0 || auth.hasRole(...roles)
    ? true
    : router.createUrlTree([auth.homeUrl()]);
};
