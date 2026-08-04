import { Injectable, inject, signal } from '@angular/core';
import { ChatApi } from './api.services';
import { ChatHub } from './chat-hub';
import { TokenStore } from './token-store';

/**
 * Shared unread-messages counter for the nav badges. Shells call init() once; the count
 * refreshes on every live push and whenever a thread view marks itself read.
 * Kept out of chat-hub.ts so AuthService's hub teardown import does not drag the whole
 * API client layer into the initial bundle.
 */
@Injectable({ providedIn: 'root' })
export class ChatUnread {
  private readonly api = inject(ChatApi);
  private readonly hub = inject(ChatHub);
  private readonly tokens = inject(TokenStore);
  private subscribed = false;
  /** User the current count belongs to — a login switch must not show the old badge. */
  private countUserId: string | null = null;
  /** Discards out-of-order unread-count responses. */
  private refreshSeq = 0;

  readonly count = signal(0);

  init(): void {
    void this.hub.start(); // idempotent; also re-binds after a login switch
    const userId = this.tokens.user?.id ?? null;
    if (userId !== this.countUserId) {
      this.countUserId = userId;
      this.count.set(0);
    }
    if (!this.subscribed) {
      this.subscribed = true;
      this.hub.messages.subscribe(() => this.refresh());
    }
    this.refresh();
  }

  refresh(): void {
    const seq = ++this.refreshSeq;
    this.api.unreadCount().subscribe((count) => {
      if (seq === this.refreshSeq) this.count.set(count);
    });
  }
}
