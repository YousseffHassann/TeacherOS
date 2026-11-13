import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { NotificationsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { MyNotification, PagedResult } from '../../core/models';
import { NotificationUnread } from '../../core/notification-unread';
import { DeviceNotifications } from './device-notifications';

const PAGE_SIZE = 20;

/**
 * The signed-in user's notification inbox. Mounted under all three shells
 * (/notifications, /portal/notifications, /family/notifications) — the API is per-user,
 * so the page needs no role logic.
 */
@Component({
  selector: 'app-notifications-page',
  imports: [DatePipe, TPipe, DeviceNotifications],
  template: `
    <div class="page-head">
      <h1>{{ 'notif.title' | t }}</h1>
      @if (unread.count() > 0) {
        <button class="btn btn-outline" (click)="markAll()">{{ 'notif.markAll' | t }}</button>
      }
    </div>

    <app-device-notifications />

    <div class="card">
      @if (result(); as r) {
        <div class="list">
          @for (item of r.items; track item.id) {
            <button type="button" class="item" [class.unread]="!item.isRead" [class.opens]="!!linkOf(item)" (click)="open(item)">
              <span class="item-head">
                <span class="item-title">{{ item.title }}</span>
                @if (!item.isRead) {
                  <span class="chip">{{ 'notif.new' | t }}</span>
                }
              </span>
              <span class="item-msg">{{ item.message }}</span>
              <span class="muted item-date">{{ item.createdAtUtc | date: 'medium' }}</span>
            </button>
          } @empty {
            <p class="muted empty">{{ 'notif.empty' | t }}</p>
          }
        </div>

        @if (r.totalPages > 1) {
          <div class="pager">
            <button class="btn btn-outline" [disabled]="r.page <= 1" (click)="load(r.page - 1)">{{ 'common.previous' | t }}</button>
            <span class="muted">{{ 'common.page' | t }} {{ r.page }} {{ 'common.of' | t }} {{ r.totalPages }} · {{ r.totalCount }} {{ 'notif.count' | t }}</span>
            <button class="btn btn-outline" [disabled]="r.page >= r.totalPages" (click)="load(r.page + 1)">{{ 'common.next' | t }}</button>
          </div>
        }
      } @else {
        <p class="muted">{{ 'common.loading' | t }}</p>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .list { display: grid; gap: 0.35rem; }
    /* A <button> so rows are keyboard-reachable; clicking a read row is a no-op unless it opens something. */
    .item {
      display: block; width: 100%; text-align: start; font: inherit; color: var(--ink);
      background: none; border: 0; border-radius: var(--radius-sm);
      padding: 0.75rem 0.85rem; cursor: default;
      transition: background-color 0.12s ease;
    }
    .item.unread { background: var(--brand-soft); cursor: pointer; }
    .item.unread:hover { background: var(--bg); }
    .item.opens { cursor: pointer; }
    .item.opens:not(.unread):hover { background: var(--bg); }
    .item-head { display: flex; align-items: center; gap: 0.5rem; flex-wrap: wrap; }
    .item-title { font-weight: 650; }
    .chip {
      background: var(--brand); color: var(--on-brand); border-radius: 999px;
      font-size: 0.66rem; font-weight: 700; padding: 0.05rem 0.45rem; letter-spacing: 0.02em;
    }
    .item-msg { display: block; color: var(--ink-soft); font-size: 0.9rem; margin-top: 0.15rem; white-space: pre-line; }
    .item-date { display: block; font-size: 0.78rem; margin-top: 0.3rem; }
    .empty { padding: 0.5rem 0.25rem; }
    .pager { display: flex; align-items: center; justify-content: space-between; gap: 0.5rem; flex-wrap: wrap; margin-top: 1rem; }
  `,
})
export class NotificationsPage {
  private readonly api = inject(NotificationsApi);
  private readonly router = inject(Router);
  protected readonly unread = inject(NotificationUnread);

  protected readonly result = signal<PagedResult<MyNotification> | null>(null);

  constructor() {
    this.load(1);
  }

  load(page: number): void {
    this.api.my(page, PAGE_SIZE).subscribe((r) => this.result.set(r));
  }

  /** A comment or reaction opens that lesson's discussion through `/inbox`, the same route a
   *  tapped push takes, so the role-specific lesson page is decided in one place. */
  protected linkOf(item: MyNotification): string | null {
    const discussion = item.type === 'LessonComment' || item.type === 'LessonCommentReaction';
    return discussion && item.relatedEntityId ? `/inbox?comments=${item.relatedEntityId}` : null;
  }

  protected open(item: MyNotification): void {
    this.read(item);
    const link = this.linkOf(item);
    if (link) void this.router.navigateByUrl(link);
  }

  read(item: MyNotification): void {
    if (item.isRead) return;
    this.api.markRead(item.id).subscribe(() => {
      this.patch((n) => (n.id === item.id ? { ...n, isRead: true } : n));
      this.unread.refresh();
    });
  }

  markAll(): void {
    this.api.markAllRead().subscribe(() => {
      this.patch((n) => ({ ...n, isRead: true }));
      this.unread.count.set(0);
    });
  }

  private patch(map: (n: MyNotification) => MyNotification): void {
    this.result.update((r) => (r ? { ...r, items: r.items.map(map) } : r));
  }
}
