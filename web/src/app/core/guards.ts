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

/** `/inbox` is where a tapped push notification lands. The server sends every recipient the
 *  same link; this forwards it to the inbox under that account's own shell — or, for an alert
 *  about a live lesson (`?lesson=`), takes a student straight into that lesson. */
export const inboxGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const lessonId = route.queryParamMap.get('lesson');
  return lessonId && auth.hasRole('Student')
    ? router.createUrlTree(['/portal/lessons', lessonId])
    : router.createUrlTree([auth.notificationsUrl()]);
};

/** Usage: { canActivate: [roleGuard], data: { roles: ['Teacher', 'CenterAdmin'] } }
 *  Users with the wrong role are sent to their own home, not an error page.
 *  `denyRoles` (optional) turns away accounts that ALSO carry one of those roles: an
 *  assistant is a Teacher too, so an allow-list alone can never exclude it. */
export const roleGuard: CanActivateFn = (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const roles = (route.data['roles'] as string[] | undefined) ?? [];
  const denied = (route.data['denyRoles'] as string[] | undefined) ?? [];
  const allowed = (roles.length === 0 || auth.hasRole(...roles)) && !(denied.length > 0 && auth.hasRole(...denied));
  return allowed ? true : router.createUrlTree([auth.homeUrl()]);
};
