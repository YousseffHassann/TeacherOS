import { Injectable, inject } from '@angular/core';
import { NavigationStart, Router } from '@angular/router';
import { SwUpdate } from '@angular/service-worker';

/** An installed app is resumed for days, never relaunched — so it has to ask. */
const CHECK_EVERY_MS = 30 * 60_000;
/** Returning to the app also asks, but not on every tab switch. */
const MIN_CHECK_GAP_MS = 5 * 60_000;

/**
 * Keeps a long-lived tab or installed app on the current build. The service worker serves
 * the bundle it cached, which is what makes the app open instantly and survive a deploy
 * mid-session — and also what would leave a phone running last month's code against
 * today's API. So: look for a newer build periodically, and once one is downloaded, switch
 * to it at the next page change by loading that page for real. Never mid-page: a reload
 * under a student halfway through an exam would cost them their answers.
 */
@Injectable({ providedIn: 'root' })
export class AppUpdate {
  /** Absent in unit tests; present but disabled under `ng serve`. */
  private readonly updates = inject(SwUpdate, { optional: true });
  private readonly router = inject(Router);
  private started = false;
  private ready = false;
  private lastCheck = Date.now();

  /** Called once, from the root component. */
  start(): void {
    const updates = this.updates;
    if (this.started || !updates?.isEnabled) return;
    this.started = true;

    updates.versionUpdates.subscribe((event) => {
      if (event.type === 'VERSION_READY') this.ready = true;
    });
    // The worker's cache no longer holds a complete build (the browser evicted part of it):
    // nothing but a fresh load recovers.
    updates.unrecoverable.subscribe(() => window.location.reload());

    const check = () => {
      this.lastCheck = Date.now();
      void updates.checkForUpdate().catch(() => undefined); // offline: try again later
    };
    setInterval(check, CHECK_EVERY_MS);
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible' && Date.now() - this.lastCheck > MIN_CHECK_GAP_MS)
        check();
    });

    this.router.events.subscribe((event) => {
      // Link clicks and router.navigate only — Back/Forward keep their history entry.
      if (
        this.ready &&
        event instanceof NavigationStart &&
        event.navigationTrigger === 'imperative'
      )
        window.location.assign(event.url);
    });
  }
}
