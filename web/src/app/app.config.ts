import { ApplicationConfig, isDevMode, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideHttpClient, withInterceptors, withXhr } from '@angular/common/http';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { provideServiceWorker } from '@angular/service-worker';

import { routes } from './app.routes';
import { authInterceptor } from './core/auth.interceptor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding()),
    provideHttpClient(withXhr(), withInterceptors([authInterceptor])),
    // The installable app and its push notifications. Production builds only: `ng serve`
    // emits no worker, so in development SwPush/SwUpdate exist but report isEnabled = false.
    // sw.js (public/) is Angular's worker plus the app-icon badge; same scope, so devices
    // that registered ngsw-worker.js move over on their next visit and keep their push.
    provideServiceWorker('sw.js', {
      enabled: !isDevMode(),
      registrationStrategy: 'registerWhenStable:30000',
      // sw.js never changes; an Angular upgrade changes the ngsw-worker.js it imports, which
      // the browser would otherwise check against its HTTP cache and could miss.
      updateViaCache: 'none',
    }),
  ],
};
