import { Component, ElementRef, computed, effect, inject, signal, viewChild } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AssistantApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, AssistantMessage, AssistantThread, ConversationSummary, PendingAction } from '../../core/models';

@Component({
  selector: 'app-assistant-page',
  imports: [FormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'assistant.title' | t }} ✨</h1>
      <button class="btn btn-outline" (click)="newConversation()">{{ 'assistant.newChat' | t }}</button>
    </div>

    <div class="assistant-layout">
      <aside class="card convo-list" [class.open]="listOpen()">
        <button type="button" class="convo-toggle icon-btn" (click)="listOpen.set(!listOpen())"
                [attr.aria-label]="'assistant.history' | t">☰</button>
        @for (c of conversations(); track c.id) {
          <div class="convo-row" [class.active]="c.id === conversationId()">
            <button type="button" class="convo-title" (click)="open(c.id)">{{ c.title }}</button>
            <button type="button" class="convo-delete" (click)="remove(c)"
                    [attr.aria-label]="'common.delete' | t">✕</button>
          </div>
        } @empty {
          <p class="muted small">{{ 'assistant.noChats' | t }}</p>
        }
      </aside>

      <section class="card thread-card">
        <div class="thread" #scroller>
          @if (messages().length === 0 && !busy()) {
            <div class="empty">
              <div class="empty-icon" aria-hidden="true">✨</div>
              <h3>{{ 'assistant.emptyTitle' | t }}</h3>
              <p class="muted">{{ 'assistant.emptyHint' | t }}</p>
              <div class="suggestions">
                @for (s of suggestionKeys; track s) {
                  <button type="button" class="suggestion" (click)="draft.set(i18n.t(s))">{{ s | t }}</button>
                }
              </div>
            </div>
          }

          @for (m of messages(); track m.id) {
            <div class="bubble-row" [class.mine]="m.role === 'User'">
              <div class="bubble" [class.user]="m.role === 'User'">
                @if (m.text) { <div class="bubble-text">{{ m.text }}</div> }
                @for (a of m.actions; track $index) {
                  <div class="action-chip" [class.ok]="a.status === 'Succeeded'"
                       [class.fail]="a.status === 'Failed' || a.status === 'Rejected'">
                    <span aria-hidden="true">{{ a.status === 'Succeeded' ? '✓' : a.status === 'PendingConfirmation' ? '…' : '✕' }}</span>
                    <span class="chip-summary">{{ a.summary }}</span>
                    @if (a.entityRoute && a.status === 'Succeeded') {
                      <a [routerLink]="a.entityRoute" class="chip-link">{{ 'assistant.view' | t }}</a>
                    }
                  </div>
                }
              </div>
            </div>
          }

          @if (pending(); as p) {
            <div class="confirm-card">
              <div class="confirm-head">
                <span aria-hidden="true">⚠️</span>
                <strong>{{ 'assistant.confirmTitle' | t }}</strong>
              </div>
              <p class="confirm-desc">{{ p.description }}</p>
              <div class="confirm-actions">
                <button class="btn btn-outline" [disabled]="busy()" (click)="resolve(p, false)">
                  {{ 'assistant.decline' | t }}
                </button>
                <button class="btn" [disabled]="busy()" (click)="resolve(p, true)">
                  {{ 'assistant.approve' | t }}
                </button>
              </div>
            </div>
          }

          @if (busy()) {
            <div class="bubble-row">
              <div class="bubble typing" aria-hidden="true"><i></i><i></i><i></i></div>
            </div>
          }

          @if (error(); as e) {
            <div class="alert alert-danger">{{ e }}</div>
          }
        </div>

        <div class="composer">
          <textarea rows="2" [(ngModel)]="draftValue" (keydown)="onKeydown($event)"
                    [placeholder]="'assistant.placeholder' | t" [disabled]="busy()"></textarea>
          <button class="btn send" (click)="send()" [disabled]="busy() || !draft().trim()">
            {{ 'assistant.send' | t }}
          </button>
        </div>
      </section>
    </div>
  `,
  styles: `
    .assistant-layout {
      display: grid; grid-template-columns: 15rem 1fr; gap: 1rem;
      min-height: calc(100dvh - 12rem);
    }
    .convo-list { padding: 0.8rem; overflow-y: auto; max-height: calc(100dvh - 11rem); }
    .convo-toggle { display: none; }
    .convo-row {
      display: flex; align-items: center; gap: 0.3rem; border-radius: var(--radius-sm);
      transition: background-color 0.12s ease;
    }
    .convo-row:hover { background: var(--brand-soft); }
    .convo-row.active { background: var(--raised); }
    .convo-title {
      flex: 1; min-width: 0; text-align: start; background: none; border: none; cursor: pointer;
      color: inherit; font: inherit; padding: 0.45rem 0.5rem;
      overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
    }
    .convo-delete {
      background: none; border: none; cursor: pointer; color: var(--ink-faint);
      padding: 0.3rem 0.4rem; border-radius: var(--radius-sm); visibility: hidden;
    }
    .convo-row:hover .convo-delete { visibility: visible; }
    .convo-delete:hover { color: var(--danger); background: var(--danger-bg); }
    .small { font-size: 0.85rem; }

    .thread-card { display: flex; flex-direction: column; padding: 0; overflow: hidden; }
    .thread { flex: 1; overflow-y: auto; padding: 1.25rem; display: flex; flex-direction: column; gap: 0.7rem; }

    .empty { text-align: center; margin: auto; padding: 2rem 1rem; }
    .empty-icon { font-size: 2.2rem; animation: gentle-float 3.2s ease-in-out infinite; }
    .suggestions { display: flex; flex-wrap: wrap; gap: 0.5rem; justify-content: center; margin-top: 1rem; }
    .suggestion {
      border: 1px solid var(--line-strong); background: var(--card); color: var(--ink-soft);
      border-radius: 999px; padding: 0.4rem 0.9rem; font-size: 0.85rem; cursor: pointer; font-family: inherit;
      transition: border-color 0.15s ease, background-color 0.15s ease;
    }
    .suggestion:hover { border-color: var(--brand); background: var(--brand-soft); }

    .bubble-row { display: flex; }
    .bubble-row.mine { justify-content: flex-end; }
    .bubble {
      max-width: 78%; border-radius: var(--radius); padding: 0.7rem 0.95rem;
      background: var(--raised); animation: rise-in 0.25s ease both;
    }
    .bubble.user { background: var(--brand-soft); }
    .bubble-text { white-space: pre-wrap; overflow-wrap: break-word; }

    .action-chip {
      display: flex; align-items: center; gap: 0.45rem; margin-top: 0.45rem;
      font-size: 0.85rem; background: var(--card); border: 1px solid var(--line);
      border-radius: var(--radius-sm); padding: 0.35rem 0.6rem;
    }
    .action-chip.ok { border-inline-start: 3px solid var(--ok); }
    .action-chip.fail { border-inline-start: 3px solid var(--danger); color: var(--ink-soft); }
    .chip-summary { min-width: 0; overflow-wrap: break-word; }
    .chip-link { font-weight: 600; white-space: nowrap; }

    .confirm-card {
      border: 1px solid var(--warn); border-inline-start-width: 3px; border-radius: var(--radius-sm);
      background: var(--warn-bg); padding: 0.8rem 1rem; animation: rise-in 0.25s ease both;
    }
    .confirm-head { display: flex; gap: 0.5rem; align-items: center; margin-bottom: 0.4rem; }
    .confirm-desc { margin: 0 0 0.7rem; white-space: pre-wrap; }
    .confirm-actions { display: flex; gap: 0.6rem; justify-content: flex-end; }

    .typing { display: inline-flex; gap: 0.3rem; padding: 0.9rem 1rem; }
    .typing i {
      width: 7px; height: 7px; border-radius: 50%; background: var(--ink-faint);
      animation: typing-bounce 1.2s ease-in-out infinite;
    }
    .typing i:nth-child(2) { animation-delay: 0.15s; }
    .typing i:nth-child(3) { animation-delay: 0.3s; }
    @keyframes typing-bounce { 0%, 60%, 100% { transform: translateY(0); opacity: 0.5; } 30% { transform: translateY(-5px); opacity: 1; } }

    .composer { display: flex; gap: 0.6rem; padding: 0.9rem; border-top: 1px solid var(--line); }
    .composer textarea {
      flex: 1; resize: none; border: 1px solid var(--line-strong); border-radius: var(--radius-sm);
      padding: 0.6rem 0.8rem; font-family: inherit; font-size: 0.95rem; background: var(--card); color: var(--ink);
    }
    .composer textarea:focus { outline: none; border-color: var(--brand); box-shadow: 0 0 0 3px var(--brand-ring); }
    .send { align-self: flex-end; }

    @media (max-width: 900px) {
      .assistant-layout { grid-template-columns: 1fr; min-height: calc(100dvh - 14rem); }
      .convo-list { position: relative; max-height: none; }
      .convo-list:not(.open) .convo-row, .convo-list:not(.open) .muted { display: none; }
      .convo-toggle { display: inline-flex; margin-bottom: 0.3rem; }
      .bubble { max-width: 90%; }
    }
  `,
})
export class AssistantPage {
  private readonly api = inject(AssistantApi);
  private readonly dialog = inject(DialogService);
  protected readonly i18n = inject(I18n);

  protected readonly conversations = signal<ConversationSummary[]>([]);
  protected readonly conversationId = signal<string | null>(null);
  protected readonly messages = signal<AssistantMessage[]>([]);
  protected readonly pending = signal<PendingAction | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly draft = signal('');
  protected readonly listOpen = signal(false);

  private readonly scroller = viewChild<ElementRef<HTMLDivElement>>('scroller');
  /** Bumped on every thread switch; in-flight responses from older epochs are dropped. */
  private epoch = 0;

  protected readonly suggestionKeys = [
    'assistant.suggestCourse',
    'assistant.suggestOverdue',
    'assistant.suggestExam',
    'assistant.suggestStats',
  ];

  // ngModel needs a settable property; keep the signal as the source of truth.
  protected get draftValue(): string { return this.draft(); }
  protected set draftValue(value: string) { this.draft.set(value); }

  constructor() {
    this.reloadConversations();
    // Keep the newest message in view whenever the thread grows.
    effect(() => {
      this.messages();
      this.pending();
      this.busy();
      const el = this.scroller()?.nativeElement;
      if (el) requestAnimationFrame(() => el.scrollTo({ top: el.scrollHeight }));
    });
  }

  protected readonly hasThread = computed(() => this.conversationId() !== null);

  private reloadConversations(): void {
    this.api.conversations().subscribe((page) => this.conversations.set(page.items));
  }

  protected newConversation(): void {
    this.epoch++;
    this.conversationId.set(null);
    this.messages.set([]);
    this.pending.set(null);
    this.error.set(null);
    this.listOpen.set(false);
  }

  protected open(id: string): void {
    this.epoch++;
    this.conversationId.set(id);
    this.error.set(null);
    this.listOpen.set(false);
    this.api.thread(id).subscribe({
      next: (thread) => this.apply(thread),
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  protected async remove(conversation: ConversationSummary): Promise<void> {
    const ok = await this.dialog.confirm({
      title: this.i18n.t('assistant.deleteChat'),
      message: conversation.title,
      danger: true,
      confirmText: this.i18n.t('common.delete'),
    });
    if (!ok) return;
    this.api.deleteConversation(conversation.id).subscribe(() => {
      if (this.conversationId() === conversation.id) this.newConversation();
      this.reloadConversations();
    });
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.isComposing) return; // IME commit must not send
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault();
      this.send();
    }
  }

  protected send(): void {
    const text = this.draft().trim();
    if (!text || this.busy()) return;
    const epoch = this.epoch;
    const optimisticId = `local-${Date.now()}`;
    this.draft.set('');
    this.error.set(null);
    // Optimistic user bubble; rolled back (and the draft restored) if the send fails.
    this.messages.update((list) => [...list, {
      id: optimisticId,
      role: 'User',
      text,
      actions: [],
      createdAtUtc: new Date().toISOString(),
    }]);
    this.busy.set(true);
    this.api.send(this.conversationId(), text).subscribe({
      next: (thread) => {
        if (epoch !== this.epoch) return; // user switched threads meanwhile
        this.busy.set(false);
        const isNew = this.conversationId() === null;
        this.conversationId.set(thread.conversationId);
        this.apply(thread);
        if (isNew) this.reloadConversations();
      },
      error: (response: HttpErrorResponse) => {
        if (epoch !== this.epoch) return;
        this.messages.update((list) => list.filter((m) => m.id !== optimisticId));
        if (!this.draft().trim()) this.draft.set(text);
        this.fail(response);
      },
    });
  }

  protected resolve(pendingAction: PendingAction, approve: boolean): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    const epoch = this.epoch;
    // The card stays visible (buttons disabled) until the server answers, so a
    // failed request leaves the teacher able to retry instead of stranding the action.
    this.api.resolvePending(pendingAction.executionIds, approve).subscribe({
      next: () => {
        if (epoch !== this.epoch) return;
        this.busy.set(false);
        // Full reload: the earlier assistant message's action chips carry final
        // statuses (and View links) only in a fresh thread fetch.
        const id = this.conversationId();
        if (id) this.open(id);
      },
      error: (response: HttpErrorResponse) => {
        if (epoch !== this.epoch) return;
        this.fail(response);
      },
    });
  }

  /** Merge a reply: full thread on open (has user turns), incremental otherwise. */
  private apply(thread: AssistantThread): void {
    const incoming = thread.messages;
    const containsUserTurns = incoming.some((m) => m.role === 'User');
    if (containsUserTurns) {
      this.messages.set(incoming);
    } else {
      this.messages.update((list) => [...list, ...incoming]);
    }
    this.pending.set(thread.pending);
  }

  private fail(response: HttpErrorResponse): void {
    this.busy.set(false);
    const problem = response.error as ApiProblem | null;
    this.error.set(
      response.status === 429
        ? this.i18n.t('assistant.rateLimited')
        : problem?.detail ?? this.i18n.t('common.error'));
  }
}
