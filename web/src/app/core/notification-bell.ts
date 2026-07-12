import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { NotificationsApi } from './api.services';
import { TPipe } from './i18n';
import { MyNotification } from './models';

/** Bell + dropdown inbox; embedded in all three shells (teacher, student, parent). */
@Component({
  selector: 'app-notification-bell',
  imports: [DatePipe, TPipe],
  template: `
    <div class="bell-wrap">
      <button class="bell" (click)="toggle()" aria-label="Notifications">
        🔔
        @if (unread() > 0) {
          <span class="dot">{{ unread() > 9 ? '9+' : unread() }}</span>
        }
      </button>

      @if (open()) {
        <div class="dropdown card">
          <div class="dd-head">
            <strong>{{ 'notif.title' | t }}</strong>
            @if (unread() > 0) {
              <button class="link" (click)="markAll()">{{ 'notif.markAll' | t }}</button>
            }
          </div>
          @if (items(); as list) {
            @if (list.length === 0) {
              <p class="muted empty">{{ 'notif.empty' | t }}</p>
            }
            @for (item of list; track item.id) {
              <div class="item" [class.unread]="!item.isRead" (click)="read(item)">
                <div class="item-title">{{ item.title }}</div>
                <div class="item-msg">{{ item.message }}</div>
                <div class="muted item-date">{{ item.createdAtUtc | date: 'short' }}</div>
              </div>
            }
          }
        </div>
      }
    </div>
  `,
  styles: `
    .bell-wrap { position: relative; }
    .bell {
      background: rgba(255,255,255,0.08); border: 0; border-radius: 8px;
      padding: 0.35rem 0.6rem; cursor: pointer; font-size: 1rem; position: relative;
    }
    .dot {
      position: absolute; top: -5px; inset-inline-end: -5px;
      background: var(--danger); color: var(--card); border-radius: 999px;
      font-size: 0.65rem; font-weight: 700; padding: 0.05rem 0.35rem;
    }
    .dropdown {
      position: absolute; top: calc(100% + 8px); inset-inline-end: 0;
      width: min(340px, 85vw); max-height: 420px; overflow-y: auto;
      z-index: 50; padding: 0.8rem; box-shadow: 0 8px 30px rgba(0,0,0,0.18);
      color: var(--ink);
    }
    .dd-head { display: flex; justify-content: space-between; align-items: center; margin-bottom: 0.5rem; }
    .link { background: none; border: 0; color: var(--brand); cursor: pointer; font-size: 0.82rem; font-weight: 600; }
    .empty { padding: 0.6rem 0; }
    .item { padding: 0.55rem 0.5rem; border-radius: 8px; cursor: pointer; }
    .item:hover { background: var(--bg); }
    .item.unread { background: var(--brand-soft); }
    .item-title { font-weight: 650; font-size: 0.9rem; }
    .item-msg { font-size: 0.84rem; color: var(--ink-soft); }
    .item-date { font-size: 0.75rem; margin-top: 0.15rem; }
  `,
})
export class NotificationBell {
  private readonly api = inject(NotificationsApi);

  protected readonly open = signal(false);
  protected readonly unread = signal(0);
  protected readonly items = signal<MyNotification[] | null>(null);

  constructor() {
    this.refreshCount();
  }

  toggle(): void {
    this.open.update((v) => !v);
    if (this.open()) {
      this.api.my(1, 15).subscribe((r) => this.items.set(r.items));
    }
  }

  read(item: MyNotification): void {
    if (item.isRead) return;
    this.api.markRead(item.id).subscribe(() => {
      this.items.update((list) => (list ?? []).map((n) => (n.id === item.id ? { ...n, isRead: true } : n)));
      this.refreshCount();
    });
  }

  markAll(): void {
    this.api.markAllRead().subscribe(() => {
      this.items.update((list) => (list ?? []).map((n) => ({ ...n, isRead: true })));
      this.unread.set(0);
    });
  }

  private refreshCount(): void {
    this.api.unreadCount().subscribe((count) => this.unread.set(count));
  }
}
