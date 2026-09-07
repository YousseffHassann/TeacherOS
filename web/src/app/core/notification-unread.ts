import { Injectable, inject, signal } from '@angular/core';
import { NavigationEnd, Router } from '@angular/router';
import { filter } from 'rxjs';
import { NotificationsApi } from './api.services';
import { TokenStore } from './token-store';

/** Polling cadence while the user sits on one page; there is no server push for notifications. */
const POLL_MS = 60_000;

/**
 * Shared unread-notifications counter for the nav badges (sidebar link, mobile-bar bell,
 * portal links). Shells call init() once; the count refreshes on every navigation, on a
 * slow timer, and whenever the notifications page marks items read. Mirrors ChatUnread.
 */
@Injectable({ providedIn: 'root' })
export class NotificationUnread {
  private readonly api = inject(NotificationsApi);
  private readonly router = inject(Router);
  private readonly tokens = inject(TokenStore);
  private subscribed = false;
  /** User the current count belongs to — a login switch must not show the old badge. */
  private countUserId: string | null = null;
  /** Discards out-of-order unread-count responses. */
  private refreshSeq = 0;

  readonly count = signal(0);

  init(): void {
    const userId = this.tokens.user?.id ?? null;
    if (userId !== this.countUserId) {
      this.countUserId = userId;
      this.count.set(0);
    }
    if (!this.subscribed) {
      this.subscribed = true;
      this.router.events
        .pipe(filter((e) => e instanceof NavigationEnd))
        .subscribe(() => this.refresh());
      setInterval(() => this.refresh(), POLL_MS);
    }
    this.refresh();
  }

  refresh(): void {
    // Root-scoped timer outlives a logout; never poll an endpoint that would answer 401.
    if (!this.tokens.user) return;
    const seq = ++this.refreshSeq;
    this.api.unreadCount().subscribe((count) => {
      if (seq === this.refreshSeq) this.count.set(count);
    });
  }
}
