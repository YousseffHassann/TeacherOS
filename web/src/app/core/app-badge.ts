import { Injectable, Injector, effect, inject, untracked } from '@angular/core';
import { AuthService } from './auth.service';
import { ChatUnread } from './chat-unread';
import { NotificationUnread } from './notification-unread';

/**
 * The number on the installed app's icon, like a native messenger's: everything still waiting
 * for the signed-in person — unread notifications plus unread chat messages, the two badges
 * their shell shows. With the app closed the service worker sets it from the count each push
 * carries (public/sw.js); while it is open this keeps it in step as things get read, and
 * clears it at sign-out so a shared family phone never shows the previous person's count.
 *
 * Started by the shells rather than the root component: the counters pull in the API client
 * layer, which must stay out of the initial bundle.
 */
@Injectable({ providedIn: 'root' })
export class AppBadge {
  private readonly auth = inject(AuthService);
  private readonly chat = inject(ChatUnread);
  private readonly notifications = inject(NotificationUnread);
  private readonly injector = inject(Injector);
  private started = false;

  /** Idempotent; every shell calls it. */
  start(): void {
    // Only installed apps have an icon to badge (iPhone: Home Screen apps, iOS 16.4+).
    if (this.started || !('setAppBadge' in navigator)) return;
    this.started = true;

    effect(
      () => {
        const count = this.auth.user() ? this.chat.count() + this.notifications.count() : 0;
        untracked(() => void showOnIcon(count));
      },
      { injector: this.injector },
    );
  }
}

async function showOnIcon(count: number): Promise<void> {
  try {
    await (count > 0 ? navigator.setAppBadge(count) : navigator.clearAppBadge());
  } catch {
    // Not installed, or notifications not allowed (iOS shows no badge without them): the
    // in-app badges still say it all.
  }
}
