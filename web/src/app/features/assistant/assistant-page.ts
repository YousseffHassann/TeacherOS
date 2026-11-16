import { Component, DestroyRef, ElementRef, computed, effect, inject, signal, viewChild, ChangeDetectionStrategy } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AssistantApi, StudentImportApi } from '../../core/api.services';
import { AssistantHub } from '../../core/assistant-hub';
import { DialogService } from '../../core/dialog';
import { SpeechService } from '../../core/speech';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, AssistantMessage, AssistantProgressUpdate, AssistantThread, ConversationSummary, PendingAction, StudentImportBatch } from '../../core/models';
import { StudentImportCard } from './student-import-card';

/** Matches the server's own cap, so an oversized file is rejected before it is uploaded. */
const MAX_IMPORT_BYTES = 5 * 1024 * 1024;

@Component({
  selector: 'app-assistant-page',
  imports: [FormsModule, RouterLink, TPipe, StudentImportCard],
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
                  <button type="button" class="suggestion" (click)="setDraft(i18n.t(s))">{{ s | t }}</button>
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

          @if (importBatch(); as batch) {
            <app-student-import-card [batch]="batch"
                                     (committed)="onImportCommitted($event)"
                                     (discarded)="importBatch.set(null)" />
          }

          @if (busy()) {
            <div class="bubble-row">
              <div class="bubble live-steps" role="status" aria-live="polite">
                @for (step of liveSteps(); track $index) {
                  <div class="live-step" [class.done]="step.kind === 'tool_done'" [class.fail]="step.kind === 'tool_failed'">
                    <span aria-hidden="true">{{ step.kind === 'tool_done' ? '✓' : step.kind === 'tool_failed' ? '✕' : '⏳' }}</span>
                    <span>{{ step.summary }}</span>
                  </div>
                }
                @if (streamingText(); as st) {
                  <div class="bubble-text">{{ st }}</div>
                }
                <div class="typing" aria-hidden="true"><i></i><i></i><i></i></div>
              </div>
            </div>
          }

          @if (error(); as e) {
            <div class="alert alert-danger">{{ e }}</div>
          }
        </div>

        @if (speech.error(); as se) {
          <div class="mic-error muted" role="status" aria-live="polite">
            {{ (se === 'denied' ? 'assistant.micDenied' : se === 'no-speech' ? 'assistant.micNoSpeech' : 'assistant.micError') | t }}
          </div>
        }
        <div class="composer">
          <input type="file" #fileInput accept=".xlsx" hidden (change)="onFilePicked($event)" />
          <button type="button" class="icon-btn attach" (click)="fileInput.click()"
                  [disabled]="busy() || uploading()"
                  [attr.aria-label]="'import.attach' | t" [title]="'import.attach' | t">
            {{ uploading() ? '⏳' : '📎' }}
          </button>
          @if (speech.supported()) {
            <button type="button" class="icon-btn mic" [class.listening]="speech.listening()"
                    (click)="toggleMic()" [disabled]="busy()"
                    [attr.aria-label]="'assistant.micStart' | t"
                    [title]="(speech.listening() ? 'assistant.micStop' : 'assistant.micStart') | t"
                    [attr.aria-pressed]="speech.listening()">🎤</button>
          }
          <textarea rows="2" [(ngModel)]="draftValue" (keydown)="onKeydown($event)"
                    [placeholder]="(speech.listening() ? 'assistant.micListening' : 'assistant.placeholder') | t"
                    [disabled]="busy()"></textarea>
          <button class="btn send" (click)="send()" [disabled]="busy() || !draft().trim()">
            {{ 'assistant.send' | t }}
          </button>
        </div>
      </section>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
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

    .live-steps { display: flex; flex-direction: column; gap: 0.3rem; }
    .live-step {
      display: flex; align-items: baseline; gap: 0.45rem; font-size: 0.85rem;
      color: var(--ink-soft); animation: rise-in 0.2s ease both;
    }
    .live-step.done { color: var(--ok); }
    .live-step.fail { color: var(--danger); }
    .typing { display: inline-flex; gap: 0.3rem; padding: 0.4rem 0 0; }
    .typing i {
      width: 7px; height: 7px; border-radius: 50%; background: var(--ink-faint);
      animation: typing-bounce 1.2s ease-in-out infinite;
    }
    .typing i:nth-child(2) { animation-delay: 0.15s; }
    .typing i:nth-child(3) { animation-delay: 0.3s; }
    @keyframes typing-bounce { 0%, 60%, 100% { transform: translateY(0); opacity: 0.5; } 30% { transform: translateY(-5px); opacity: 1; } }

    .composer { display: flex; gap: 0.6rem; padding: 0.9rem; border-top: 1px solid var(--line); align-items: flex-end; }
    .mic, .attach { flex: none; font-size: 1.05rem; }
    .mic.listening {
      border-color: var(--danger); background: var(--danger-bg);
      animation: mic-pulse 1.4s ease-in-out infinite;
    }
    @keyframes mic-pulse {
      0%, 100% { box-shadow: 0 0 0 0 var(--danger-bg); }
      50% { box-shadow: 0 0 0 6px transparent; }
    }
    .mic-error { padding: 0 1rem 0.4rem; font-size: 0.82rem; }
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
  private readonly imports = inject(StudentImportApi);
  private readonly hub = inject(AssistantHub);
  private readonly dialog = inject(DialogService);
  protected readonly i18n = inject(I18n);
  protected readonly speech = inject(SpeechService);

  protected readonly conversations = signal<ConversationSummary[]>([]);
  protected readonly conversationId = signal<string | null>(null);
  protected readonly messages = signal<AssistantMessage[]>([]);
  protected readonly pending = signal<PendingAction | null>(null);
  protected readonly busy = signal(false);
  /** Steps pushed over SignalR while a send/approval is in flight. */
  protected readonly liveSteps = signal<AssistantProgressUpdate[]>([]);
  /** The assistant's reply text streamed so far this turn; cleared once the POST resolves. */
  protected readonly streamingText = signal('');
  /** Conversation the current live feed belongs to (adopted for new conversations). */
  private liveConversationId: string | null = null;
  protected readonly error = signal<string | null>(null);
  protected readonly draft = signal('');
  protected readonly listOpen = signal(false);
  /** The roster awaiting review, if the teacher has attached one this session. */
  protected readonly importBatch = signal<StudentImportBatch | null>(null);
  protected readonly uploading = signal(false);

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
  protected set draftValue(value: string) {
    this.draft.set(value);
    // A manual edit while dictating becomes the new base so interim results
    // append to it instead of overwriting what was typed.
    if (this.speech.listening()) this.dictationBase = value;
  }

  /** Draft content at dictation start; interim results render appended to it. */
  private dictationBase = '';

  constructor() {
    inject(DestroyRef).onDestroy(() => this.speech.abort());
    // Live progress is an enhancement: without a hub connection the feed stays
    // quiet and only the typing dots show.
    void this.hub.start();
    this.hub.updates.pipe(takeUntilDestroyed()).subscribe((update) => {
      if (!this.busy()) return;
      // Only this thread's steps: all the user's tabs share one per-user group.
      // A brand-new conversation has no id until the POST returns — adopt the
      // first accepted update's id and filter the rest against it.
      const current = this.conversationId() ?? this.liveConversationId;
      if (current !== null && update.conversationId !== current) return;
      this.liveConversationId = update.conversationId;
      // Reply text streams in fragments; append them to the live bubble. The final,
      // persisted message replaces this buffer when the POST resolves (busy -> false).
      if (update.kind === 'text_delta') {
        this.streamingText.update((text) => text + (update.summary ?? ''));
        return;
      }
      this.liveSteps.update((steps) => {
        // A tool_done/tool_failed replaces its tool_running row; thinking dedupes.
        if (update.kind === 'tool_done' || update.kind === 'tool_failed') {
          for (let i = steps.length - 1; i >= 0; i--) {
            if (steps[i].kind === 'tool_running' && steps[i].toolName === update.toolName) {
              return [...steps.slice(0, i), update, ...steps.slice(i + 1)];
            }
          }
        }
        if (update.kind === 'thinking' && steps[steps.length - 1]?.kind === 'thinking') return steps;
        if (update.kind === 'thinking') return steps; // dots already say "thinking"
        return [...steps, update];
      });
    });
    // Stream interim recognition into the composer, appended to what was typed.
    effect(() => {
      const interim = this.speech.interim();
      if (this.speech.listening() && interim) this.draft.set(this.joinDictation(this.dictationBase, interim));
    });
    this.reloadConversations();
    // Keep the newest message in view whenever the thread grows.
    effect(() => {
      this.messages();
      this.pending();
      this.busy();
      this.liveSteps();
      this.streamingText();
      const el = this.scroller()?.nativeElement;
      if (el) requestAnimationFrame(() => el.scrollTo({ top: el.scrollHeight }));
    });
    effect(() => {
      if (!this.busy()) {
        this.liveSteps.set([]);
        this.streamingText.set('');
        this.liveConversationId = null;
      }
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

  protected setDraft(value: string): void {
    this.draftValue = value;
  }

  /**
   * Attach a roster. The file goes to its own endpoint (not through the chat), so the sheet's
   * contents never reach the model — the assistant only ever sees counts and row numbers.
   */
  protected onFilePicked(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    // Clear immediately so picking the same file again still fires a change event.
    input.value = '';
    if (!file) return;

    if (!file.name.toLowerCase().endsWith('.xlsx')) {
      this.error.set(this.i18n.t('import.wrongType'));
      return;
    }
    if (file.size > MAX_IMPORT_BYTES) {
      this.error.set(this.i18n.t('import.tooBig'));
      return;
    }

    this.uploading.set(true);
    this.error.set(null);
    this.imports.upload(file).subscribe({
      next: (batch) => {
        this.uploading.set(false);
        this.importBatch.set(batch);
      },
      error: (response: HttpErrorResponse) => {
        this.uploading.set(false);
        this.fail(response);
      },
    });
  }

  /**
   * Keep the page's copy in step with the card's. The card goes on showing the outcome
   * (created/failed per row) until the teacher dismisses it — no chat message is fabricated
   * on their behalf.
   */
  protected onImportCommitted(batch: StudentImportBatch): void {
    this.importBatch.set(batch);
  }

  protected toggleMic(): void {
    if (this.speech.listening()) {
      this.speech.stop();
      return;
    }
    this.dictationBase = this.draft();
    const lang = this.i18n.lang() === 'ar' ? 'ar-EG' : 'en-US';
    this.speech.start(lang, (final) => {
      this.dictationBase = this.joinDictation(this.dictationBase, final);
      this.draft.set(this.dictationBase);
    });
  }

  private joinDictation(base: string, text: string): string {
    return base.length === 0 || base.endsWith(' ') ? base + text : `${base} ${text}`;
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
    if (this.speech.listening()) this.speech.abort();
    this.dictationBase = '';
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
