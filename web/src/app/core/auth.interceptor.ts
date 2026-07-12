import {
  HttpErrorResponse,
  HttpHandlerFn,
  HttpInterceptorFn,
  HttpRequest,
} from '@angular/common/http';
import { inject } from '@angular/core';
import { Observable, catchError, finalize, shareReplay, switchMap, throwError } from 'rxjs';
import { AuthResponse } from './models';
import { AuthService } from './auth.service';
import { I18n } from './i18n';
import { TokenStore } from './token-store';

/** In-flight refresh shared across requests so a burst of 401s triggers one refresh. */
let refreshInFlight: Observable<AuthResponse> | null = null;

export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const store = inject(TokenStore);
  const auth = inject(AuthService);
  const i18n = inject(I18n);

  // Server-side messages (validation etc.) follow the UI language.
  const localized = request.clone({ setHeaders: { 'Accept-Language': i18n.lang() } });
  const authenticated = withToken(localized, store.accessToken);

  return next(authenticated).pipe(
    catchError((error: HttpErrorResponse) => {
      const isAuthEndpoint = request.url.includes('/auth/');
      if (error.status !== 401 || isAuthEndpoint || !store.refreshToken) {
        return throwError(() => error);
      }

      refreshInFlight ??= auth.refresh().pipe(
        finalize(() => (refreshInFlight = null)),
        shareReplay(1),
      );

      return refreshInFlight.pipe(
        switchMap((response) => next(withToken(request, response.accessToken))),
        catchError((refreshError) => {
          auth.logout();
          return throwError(() => refreshError);
        }),
      );
    }),
  );
};

function withToken(request: HttpRequest<unknown>, token: string | null): HttpRequest<unknown> {
  return token
    ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } })
    : request;
}
