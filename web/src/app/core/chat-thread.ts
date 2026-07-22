import { DatePipe } from '@angular/common';
import { Component, ElementRef, effect, inject, input, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { fromEvent } from 'rxjs';
import { ChatApi } from './api.services';
import { AuthService } from './auth.service';
import { ChatHub } from './chat-hub';
import { ChatUnread } from './chat-unread';
import { I18n, TPipe } from './i18n';
import { ApiProblem, ChatMessage } from './models';
import { TokenStore } from './token-store';

const PAGE = 50;

/**
 * One message thread: history, live pushes, composer. Shared by the teacher inbox and the
 * student/parent portal pages — "my side" is derived from the caller's role, so the same
 * component renders correctly in both shells.
 */
@Component({
  selector: 'app-chat-thread',
  imports: [DatePipe, FormsModule, TPipe],
  template: `
    <div class="thread">
      <div class="scroll" #scroller>
        @if (hasMore()) {
          <button class="btn btn-outline btn-small earlier" (click)="loadEarlier()" [disabled]="loadingOlder()">
            {{ 'chat.loadEarlier' | t }}
          </button>
        }
        @for (message of messages(); track message.id) {
          <div class="bubble-row" [class.mine]="isMine(message)">
            <div class="bubble">
              @if (!isOwn(message)) {
                <div class="sender muted">{{ i18n.name(message.senderName, message.senderNameAr) }}</div>
              }
              <div class="body" dir="auto">{{ message.body }}</div>
              <div class="time muted">{{ message.sentAtUtc | date: 'short' }}</div>
            </div>
          </div>
        } @empty {
          <p class="muted empty">{{ (loading() ? 'common.loading' : 'chat.noMessages') | t }}</p>
        }
      </div>

      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      <form class="composer no-print" (ngSubmit)="send()">
        <textarea
          [placeholder]="'chat.typeMessage' | t"
          [(ngModel)]="draft"
          name="draft"
          rows="1"
          dir="auto"
          (keydown.enter)="onEnter($event)"
        ></textarea>
        <button class="btn btn-primary" type="submit" [disabled]="sending() || !draft.trim()">
          {{ 'chat.send' | t }}
        </button>
      </form>
    </div>
  `,
  styles: `
    .thread { display: flex; flex-direction: column; min-height: 0; height: 100%; }
    .scroll { flex: 1; overflow-y: auto; display: flex; flex-direction: column; gap: 0.45rem; padding: 0.8rem 0.4rem; min-height: 12rem; }
    .earlier { align-self: center; margin-bottom: 0.4rem; }
    .empty { text-align: center; margin: auto; }
    .bubble-row { display: flex; }
    .bubble-row.mine { justify-content: flex-end; }
    .bubble {
      max-width: min(75%, 34rem); background: var(--bg); border: 1px solid var(--line);
      border-radius: 14px; border-start-start-radius: 4px; padding: 0.45rem 0.7rem;
    }
    .bubble-row.mine .bubble {
      background: var(--brand-soft); border-color: transparent;
      border-start-start-radius: 14px; border-start-end-radius: 4px;
    }
    .sender { font-size: 0.72rem; font-weight: 700; margin-bottom: 0.1rem; }
    .body { white-space: pre-wrap; word-break: break-word; font-size: 0.92rem; }
    .time { font-size: 0.68rem; margin-top: 0.15rem; text-align: end; }
    .composer { display: flex; gap: 0.5rem; align-items: flex-end; padding-top: 0.6rem; border-top: 1px solid var(--line); }
    .composer textarea {
      flex: 1; resize: none; border: 1px solid var(--line); border-radius: 10px;
      padding: 0.55rem 0.75rem; font: inherit; background: var(--card); color: var(--ink);
      max-height: 8rem;
    }
  `,
})
export class ChatThread {
  readonly conversationId = input.required<string>();

  private readonly api = inject(ChatApi);
  private readonly hub = inject(ChatHub);
  private readonly unread = inject(ChatUnread);
  private readonly auth = inject(AuthService);
  private readonly tokens = inject(TokenStore);
  protected readonly i18n = inject(I18n);
  private readonly scroller = viewChild.required<ElementRef<HTMLDivElement>>('scroller');

  protected readonly messages = signal<ChatMessage[]>([]);
  protected readonly loading = signal(true);
  protected readonly hasMore = signal(false);
  protected readonly loadingOlder = signal(false);
  protected readonly sending = signal(false);
  protected readonly error = signal<string | null>(null);
  protected draft = '';
  /** Set while an incoming push arrived in a hidden tab; read receipts wait for visibility. */
  private pendingRead = false;

  private readonly iAmStaff = this.auth.hasRole('Teacher', 'CenterAdmin', 'PlatformAdmin');

  constructor() {
    effect(() => this.reload(this.conversationId()));

    this.hub.messages.pipe(takeUntilDestroyed()).subscribe((message) => {
      if (message.conversationId !== this.conversationId()) return;
      this.append(message, { autoScrollOnlyNearBottom: true });
      // Marking read requires the reader to actually see the thread — a background
      // tab keeps the unread badge honest until the user comes back.
      if (document.hidden) this.pendingRead = true;
      else this.markRead();
    });

    fromEvent(document, 'visibilitychange').pipe(takeUntilDestroyed()).subscribe(() => {
      if (!document.hidden && this.pendingRead) {
        this.pendingRead = false;
        this.markRead();
      }
    });
  }

  protected isMine(message: ChatMessage): boolean {
    return message.sentByStaff === this.iAmStaff;
  }

  /** Written by this very user (vs. a colleague on the same side of a shared inbox). */
  protected isOwn(message: ChatMessage): boolean {
    return message.senderUserId === this.tokens.user?.id;
  }

  protected onEnter(event: Event): void {
    const keyboard = event as KeyboardEvent;
    if (keyboard.shiftKey || keyboard.isComposing) return; // newline / IME confirmation
    event.preventDefault();
    this.send();
  }

  protected send(): void {
    const body = this.draft.trim();
    if (!body || this.sending()) return;
    this.sending.set(true);
    this.error.set(null);
    this.api.send(this.conversationId(), body).subscribe({
      next: (message) => {
        this.draft = '';
        this.sending.set(false);
        this.append(message, { autoScrollOnlyNearBottom: false });
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
        this.sending.set(false);
      },
    });
  }

  protected loadEarlier(): void {
    const id = this.conversationId();
    const oldest = this.messages()[0];
    if (!oldest || this.loadingOlder()) return;
    this.loadingOlder.set(true);
    this.api.messages(id, oldest.sentAtUtc, PAGE).subscribe({
      next: (older) => {
        this.loadingOlder.set(false);
        if (id !== this.conversationId()) return; // switched threads mid-request
        this.hasMore.set(older.length === PAGE);
        const el = this.scroller().nativeElement;
        const heightBefore = el.scrollHeight;
        this.messages.update((current) => [...older, ...current]);
        // Keep the reader anchored on the message they were looking at.
        requestAnimationFrame(() => { el.scrollTop += el.scrollHeight - heightBefore; });
      },
      error: () => this.loadingOlder.set(false),
    });
  }

  private reload(conversationId: string): void {
    this.messages.set([]);
    this.loading.set(true);
    this.pendingRead = false;
    this.api.messages(conversationId, undefined, PAGE).subscribe({
      next: (latest) => {
        if (conversationId !== this.conversationId()) return; // stale response for a previous thread
        this.loading.set(false);
        this.messages.set(latest);
        this.hasMore.set(latest.length === PAGE);
        this.scrollToBottom();
        this.markRead();
      },
      error: (response: HttpErrorResponse) => {
        if (conversationId !== this.conversationId()) return;
        this.loading.set(false);
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
      },
    });
  }

  /** Push and REST both deliver the sender's own message — keep one copy. */
  private append(message: ChatMessage, options: { autoScrollOnlyNearBottom: boolean }): void {
    if (this.messages().some((m) => m.id === message.id)) return;
    const el = this.scroller().nativeElement;
    const nearBottom = el.scrollHeight - el.scrollTop - el.clientHeight < 120;
    this.messages.update((current) => [...current, message]);
    if (!options.autoScrollOnlyNearBottom || nearBottom) this.scrollToBottom();
  }

  private markRead(): void {
    const id = this.conversationId();
    this.api.markRead(id).subscribe(() => this.unread.refresh());
  }

  private scrollToBottom(): void {
    requestAnimationFrame(() => {
      const el = this.scroller().nativeElement;
      el.scrollTop = el.scrollHeight;
    });
  }
}
