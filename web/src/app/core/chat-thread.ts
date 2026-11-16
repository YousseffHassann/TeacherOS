import { Component, ElementRef, computed, effect, inject, input, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { fromEvent } from 'rxjs';
import { ChatApi } from './api.services';
import { AuthService } from './auth.service';
import { chatDay, chatTime, sameDay } from './chat-format';
import { ChatHub } from './chat-hub';
import { ChatUnread } from './chat-unread';
import { I18n, TPipe } from './i18n';
import { ApiProblem, ChatMessage } from './models';
import { TokenStore } from './token-store';

const PAGE = 50;
/** Messages one person sends within this long of each other read as one block. */
const RUN_MS = 5 * 60_000;

/** A message as the thread lays it out. */
interface Row {
  message: ChatMessage;
  mine: boolean;
  /** Starts a block: a new day, another sender, or a pause. */
  first: boolean;
  /** Day separator shown above it, on a day's first message. */
  day: string | null;
  sender: string | null;
  time: string;
}

/**
 * One message thread: history, live pushes, composer. Shared by the teacher inbox and the
 * student/parent portal pages — "my side" is derived from the caller's role, so the same
 * component renders correctly in both shells.
 */
@Component({
  selector: 'app-chat-thread',
  imports: [FormsModule, TPipe],
  template: `
    <div class="scroll" #scroller>
      @if (hasMore()) {
        <button class="btn btn-outline btn-small earlier" (click)="loadEarlier()" [disabled]="loadingOlder()">
          {{ 'chat.loadEarlier' | t }}
        </button>
      }
      @for (row of rows(); track row.message.id) {
        @if (row.day) {
          <div class="day"><span>{{ row.day }}</span></div>
        }
        <div class="row" [class.mine]="row.mine" [class.first]="row.first">
          <div class="bubble">
            @if (row.sender) {
              <div class="sender">{{ row.sender }}</div>
            }
            <div class="text" dir="auto">{{ row.message.body }}</div>
            <span class="time">{{ row.time }}</span>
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
        #box
        [placeholder]="'chat.typeMessage' | t"
        [(ngModel)]="draft"
        name="draft"
        rows="1"
        dir="auto"
        (input)="fitToText()"
        (keydown.enter)="onEnter($event)"
      ></textarea>
      <button
        class="send"
        type="submit"
        [disabled]="sending() || !draft.trim()"
        [attr.aria-label]="'chat.send' | t"
        [title]="'chat.send' | t"
      >
        <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3.4 20.4 21 12 3.4 3.6v6.5L16 12 3.4 13.9z" /></svg>
      </button>
    </form>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    /* Fills whatever card holds it: messages scroll, the composer stays in view. */
    :host { display: flex; flex-direction: column; flex: 1; min-height: 0; }
    .scroll {
      flex: 1; min-height: 0; overflow-y: auto; overscroll-behavior: contain;
      display: flex; flex-direction: column; padding: 0.6rem clamp(0.6rem, 3%, 1.4rem) 0.9rem;
      background: var(--bg);
    }
    .earlier { align-self: center; margin-top: 0.4rem; }
    .empty { margin: auto; text-align: center; }
    .day { align-self: center; margin: 0.9rem 0 0.2rem; }
    .day span {
      display: inline-block; background: var(--card); border: 1px solid var(--line); border-radius: 999px;
      padding: 0.15rem 0.8rem; font-size: 0.74rem; font-weight: 600; color: var(--ink-soft);
    }
    .row { display: flex; margin-top: 3px; }
    .row.first { margin-top: 0.6rem; }
    .row.mine { justify-content: flex-end; }
    /* Short texts keep their time on the same line; long ones push it under, at the end. */
    .bubble {
      max-width: min(80%, 36rem); display: flex; flex-wrap: wrap; align-items: flex-end; column-gap: 0.65rem;
      padding: 0.4rem 0.75rem 0.3rem; border-radius: 16px; background: var(--card); color: var(--ink);
      border: 1px solid var(--line); box-shadow: 0 1px 1px rgba(16, 24, 40, 0.04);
    }
    .row.first .bubble { border-start-start-radius: 5px; }
    .row.mine .bubble { background: var(--brand); color: var(--on-brand); border-color: transparent; }
    .row.mine.first .bubble { border-start-start-radius: 16px; border-start-end-radius: 5px; }
    .sender { flex-basis: 100%; font-size: 0.74rem; font-weight: 700; color: var(--brand); }
    .row.mine .sender { color: inherit; opacity: 0.85; }
    .text { min-width: 0; white-space: pre-wrap; word-break: break-word; font-size: 0.94rem; line-height: 1.55; }
    .time { margin-inline-start: auto; font-size: 0.68rem; line-height: 1.9; color: var(--ink-faint); white-space: nowrap; }
    .row.mine .time { color: inherit; opacity: 0.75; }
    .alert { margin: 0.5rem 0.75rem 0; }
    .composer {
      display: flex; align-items: flex-end; gap: 0.5rem; padding: 0.6rem 0.75rem;
      border-top: 1px solid var(--line); background: var(--card);
    }
    .composer textarea {
      flex: 1; resize: none; min-height: 2.75rem; max-height: 8rem; overflow-y: auto;
      border: 1px solid var(--line); border-radius: 1.4rem; padding: 0.6rem 1rem;
      font: inherit; font-size: 0.94rem; line-height: 1.4; background: var(--bg); color: var(--ink);
    }
    .composer textarea:focus { outline: none; border-color: var(--brand); box-shadow: 0 0 0 3px var(--brand-ring); }
    .send {
      flex: none; width: 2.75rem; height: 2.75rem; border: 0; border-radius: 50%; display: grid; place-items: center;
      background: var(--brand); color: var(--on-brand); cursor: pointer; transition: background 0.15s, opacity 0.15s;
    }
    .send:hover:not(:disabled) { background: var(--brand-strong); }
    .send:disabled { opacity: 0.4; cursor: default; }
    .send svg { width: 1.2rem; height: 1.2rem; fill: currentColor; }
    :host-context(html[dir='rtl']) .send svg { transform: scaleX(-1); }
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
  private readonly box = viewChild.required<ElementRef<HTMLTextAreaElement>>('box');

  protected readonly messages = signal<ChatMessage[]>([]);
  protected readonly rows = computed<Row[]>(() => {
    const messages = this.messages();
    return messages.map((message, i) => {
      const previous = messages[i - 1];
      const newDay = !previous || !sameDay(previous.sentAtUtc, message.sentAtUtc);
      const first = newDay || !sameRun(previous, message);
      return {
        message,
        mine: this.isMine(message),
        first,
        day: newDay ? chatDay(message.sentAtUtc, this.i18n) : null,
        sender: first && this.namesSender(message)
          ? this.i18n.name(message.senderName, message.senderNameAr)
          : null,
        time: chatTime(message.sentAtUtc, this.i18n),
      };
    });
  });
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

  /**
   * Staff messages carry their writer's name — a colleague in the shared inbox, or whichever
   * teacher answered a student/parent. A participant is alone on their side and the thread's
   * header already names them, and nobody needs their own name.
   */
  private namesSender(message: ChatMessage): boolean {
    return message.sentByStaff && message.senderUserId !== this.tokens.user?.id;
  }

  /** The composer grows with what is typed, up to its max height (then it scrolls). */
  protected fitToText(): void {
    const box = this.box().nativeElement;
    const borders = box.offsetHeight - box.clientHeight;
    box.style.height = 'auto';
    box.style.height = `${box.scrollHeight + borders}px`;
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
        this.box().nativeElement.style.height = '';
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

function sameRun(earlier: ChatMessage, later: ChatMessage): boolean {
  return earlier.senderUserId === later.senderUserId &&
    Date.parse(later.sentAtUtc) - Date.parse(earlier.sentAtUtc) < RUN_MS;
}
