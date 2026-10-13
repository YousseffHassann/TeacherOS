import { HttpClient } from '@angular/common/http';
import { Injectable, Injector, computed, effect, inject, signal, untracked } from '@angular/core';
import { Router } from '@angular/router';
import { SwPush } from '@angular/service-worker';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../environments/environment';
import { AuthService } from './auth.service';
import { isIosDevice, isStandaloneApp } from './install';

/** What the "notifications on this device" control should show. */
export type PushState =
  /** Nothing to offer: a dev build (no service worker), an old browser, signed out, or a
   *  server without push keys. */
  | 'unavailable'
  /** iPhone/iPad in a browser tab — Apple only delivers push to an app on the Home Screen. */
  | 'needs-install'
  | 'off'
  | 'on'
  /** The person refused the browser's prompt; only the browser's site settings undo that. */
  | 'blocked';

/**
 * Screens a tapped notification must not pull anyone out of: an exam in progress keeps its
 * answers only in the page, and an Arena round is live. The tap still brings the app to the
 * front and the bell already shows the new count.
 */
const STAY_PUT = [/\/exams\/[^/]+\/take$/, /\/arena\/[^/]+/];

interface PushConfig {
  enabled: boolean;
  publicKey: string | null;
}

/**
 * Web Push for this device. The browser owns the subscription (it survives sign-out and
 * restarts); the server only needs to know which account it belongs to right now. So this
 * keeps the two in step: whenever someone signs in, an existing subscription is re-attached
 * to them, and whenever the session ends it is detached — a shared family phone must not
 * keep showing the previous person's alerts.
 *
 * Talks to HttpClient directly, like AuthService: it is created at startup, and going
 * through api.services.ts would pull the whole API client layer into the initial bundle.
 */
@Injectable({ providedIn: 'root' })
export class PushNotifications {
  private readonly http = inject(HttpClient);
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  /** Absent in unit tests; present but disabled under `ng serve`. */
  private readonly swPush = inject(SwPush, { optional: true });
  private readonly base = `${environment.apiUrl}/notifications/push`;

  readonly state = signal<PushState>('unavailable');
  readonly busy = signal(false);
  /** True after a failed attempt to turn notifications on; cleared by the next attempt. */
  readonly failed = signal(false);

  private readonly userId = computed(() => this.auth.user()?.id ?? null);
  /** Fetched ahead of the click: the permission prompt must open inside the tap itself,
   *  and Safari stops treating it as one after a network round trip. */
  private config: PushConfig | null = null;
  /** Bumped on every sign-in/out so a slow step from the previous session cannot land late. */
  private run = 0;
  private started = false;

  /** Called once, from the root component. */
  start(): void {
    if (this.started || !this.swPush?.isEnabled) return;
    this.started = true;

    effect(
      () => {
        const userId = this.userId();
        untracked(() => void this.sync(userId !== null));
      },
      { injector: this.injector },
    );

    // The worker focuses the app when a notification is tapped; getting to where the
    // notification points (the address the worker opens when the app was closed) is ours.
    this.swPush.notificationClicks.subscribe(({ notification }) => {
      const path = this.router.url.split(/[?#]/)[0];
      if (STAY_PUT.some((route) => route.test(path))) return;
      const target: unknown = notification.data?.onActionClick?.default?.url;
      void this.router.navigateByUrl(
        typeof target === 'string' && target.startsWith('/inbox') ? target : '/inbox',
      );
    });
  }

  /** Must be called straight from a click handler (see {@link config}). */
  async enable(): Promise<void> {
    const key = this.config?.publicKey;
    if (!key || !this.swPush || this.busy()) return;
    this.busy.set(true);
    this.failed.set(false);
    try {
      const subscription = await this.swPush.requestSubscription({ serverPublicKey: key });
      await this.register(subscription);
      this.state.set('on');
    } catch {
      const blocked = Notification.permission === 'denied';
      this.state.set(blocked ? 'blocked' : 'off');
      this.failed.set(!blocked);
    } finally {
      this.busy.set(false);
    }
  }

  async disable(): Promise<void> {
    if (!this.swPush || this.busy()) return;
    this.busy.set(true);
    try {
      const subscription = await this.currentSubscription();
      if (subscription) {
        this.detach(subscription.endpoint);
        await subscription.unsubscribe();
      }
      this.state.set('off');
    } catch {
      // Leave the switch as it was; the next sync re-reads the real state.
    } finally {
      this.busy.set(false);
    }
  }

  /** Brings the server in line with this device for whoever is (or is no longer) signed in. */
  private async sync(signedIn: boolean): Promise<void> {
    const run = ++this.run;
    const stale = () => run !== this.run;
    try {
      if (!signedIn) {
        this.state.set('unavailable');
        const leftover = await this.currentSubscription();
        if (leftover && !stale()) this.detach(leftover.endpoint);
        return;
      }

      this.config ??= await firstValueFrom(this.http.get<PushConfig>(`${this.base}/config`));
      if (stale()) return;
      if (!this.config.enabled || !this.config.publicKey) return this.state.set('unavailable');

      if (!('PushManager' in window) || !('Notification' in window)) {
        return this.state.set(
          isIosDevice() && !isStandaloneApp() ? 'needs-install' : 'unavailable',
        );
      }
      if (Notification.permission === 'denied') return this.state.set('blocked');

      let subscription = await this.currentSubscription();
      if (stale()) return;
      if (!subscription || Notification.permission !== 'granted') return this.state.set('off');

      if (!subscribedWith(subscription, this.config.publicKey)) {
        // The server's key pair was replaced, so this subscription can never be delivered
        // to again. Permission is already granted — swap it quietly for a fresh one.
        await subscription.unsubscribe();
        subscription = await this.swPush!.requestSubscription({
          serverPublicKey: this.config.publicKey,
        });
        if (stale()) return;
      }
      await this.register(subscription);
      if (!stale()) this.state.set('on');
    } catch {
      // Offline, or the API said no (402 for an expired center). Push is an extra: say
      // nothing and let the next start try again.
      if (!stale()) this.state.set('unavailable');
    }
  }

  private currentSubscription(): Promise<PushSubscription | null> {
    return firstValueFrom(this.swPush!.subscription);
  }

  private register(subscription: PushSubscription): Promise<void> {
    return firstValueFrom(
      this.http.post<void>(`${this.base}/subscriptions`, subscription.toJSON()),
    );
  }

  /** Best-effort and anonymous on the server: it has to work after the session is gone. */
  private detach(endpoint: string): void {
    this.http.post(`${this.base}/unsubscribe`, { endpoint }).subscribe({ error: () => undefined });
  }
}

/** Whether a browser subscription was created against this VAPID public key (base64url). */
export function subscribedWith(subscription: PushSubscription, publicKey: string): boolean {
  const key = subscription.options?.applicationServerKey;
  if (!key) return true; // not exposed by this browser — assume it matches rather than churn
  let binary = '';
  for (const byte of new Uint8Array(key)) binary += String.fromCharCode(byte);
  const base64Url = btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  return base64Url === publicKey.replace(/=+$/, '');
}
