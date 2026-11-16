import { Component, DestroyRef, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { PortalKnowledgeApi } from '../core/api.services';
import { SpeechService } from '../core/speech';
import { I18n, TPipe } from '../core/i18n';
import { ApiProblem, AskResult, AskableCourse } from '../core/models';

@Component({
  selector: 'app-portal-ask',
  imports: [DatePipe, FormsModule, TPipe],
  template: `
    <h1>{{ 'sportal.askAi' | t }} ✨</h1>
    <p class="muted">{{ 'sportal.askHint' | t }}</p>

    @if (courses(); as list) {
      <div class="course-chips">
        @for (c of list; track c.courseId) {
          <button type="button" class="chip" [class.active]="c.courseId === courseId()"
                  [disabled]="!c.hasMaterials" [title]="!c.hasMaterials ? ('sportal.askNoMaterials' | t) : ''"
                  (click)="courseId.set(c.courseId)">
            {{ c.title }}
            @if (!c.hasMaterials) { <span class="muted">({{ 'sportal.askNoMaterialsShort' | t }})</span> }
          </button>
        } @empty {
          <p class="muted">{{ 'sportal.askNoCourses' | t }}</p>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }

    <div class="card ask-card">
      @if (speech.error(); as se) {
        <div class="alert alert-danger" role="status" aria-live="polite">
          {{ (se === 'denied' ? 'assistant.micDenied' : se === 'no-speech' ? 'assistant.micNoSpeech' : 'assistant.micError') | t }}
        </div>
      }
      <div class="composer">
        @if (speech.supported()) {
          <button type="button" class="icon-btn mic" [class.listening]="speech.listening()"
                  (click)="toggleMic()" [disabled]="busy()"
                  [attr.aria-label]="'assistant.micStart' | t"
                  [attr.aria-pressed]="speech.listening()">🎤</button>
        }
        <textarea rows="2" [(ngModel)]="questionValue" (keydown)="onKeydown($event)"
                  [placeholder]="(speech.listening() ? 'assistant.micListening' : 'sportal.askPlaceholder') | t"
                  [disabled]="busy() || !courseId()"></textarea>
        <button class="btn" (click)="ask()" [disabled]="busy() || !courseId() || !question().trim()">
          {{ busy() ? ('sportal.askThinking' | t) : ('sportal.askSend' | t) }}
        </button>
      </div>

      @if (error(); as e) {
        <div class="alert alert-danger">{{ e }}</div>
      }

      @if (result(); as r) {
        <div class="answer" [class.ungrounded]="!r.grounded">
          <div class="answer-text">{{ r.answer }}</div>
          @if (r.sources.length > 0) {
            <div class="sources">
              <span class="muted">{{ 'sportal.askSources' | t }}</span>
              @for (s of r.sources; track s) { <span class="badge badge-off">{{ s }}</span> }
            </div>
          }
        </div>
      }
    </div>

    @if (history(); as items) {
      @if (items.length > 0) {
        <div class="card">
          <h3>{{ 'sportal.askHistory' | t }}</h3>
          @for (h of items; track h.id) {
            <div class="history-item">
              <div class="history-q">{{ h.question }}</div>
              <div class="history-a" [class.ungrounded]="!h.grounded">{{ h.answer }}</div>
              <div class="muted small">{{ h.createdAtUtc | date: 'medium' }}</div>
            </div>
          }
        </div>
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .course-chips { display: flex; flex-wrap: wrap; gap: 0.5rem; margin: 0.8rem 0 1rem; }
    .chip {
      border: 1px solid var(--line-strong); background: var(--card); color: var(--ink);
      border-radius: 999px; padding: 0.4rem 0.95rem; cursor: pointer; font-family: inherit; font-size: 0.9rem;
      transition: border-color 0.15s ease, background-color 0.15s ease;
    }
    .chip.active { border-color: var(--brand); background: var(--brand-soft); font-weight: 600; }
    .chip:disabled { opacity: 0.55; cursor: not-allowed; }

    .ask-card { margin-bottom: 1rem; }
    .composer { display: flex; gap: 0.6rem; align-items: flex-end; }
    .composer textarea {
      flex: 1; resize: none; border: 1px solid var(--line-strong); border-radius: var(--radius-sm);
      padding: 0.6rem 0.8rem; font-family: inherit; font-size: 0.95rem; background: var(--card); color: var(--ink);
    }
    .composer textarea:focus { outline: none; border-color: var(--brand); box-shadow: 0 0 0 3px var(--brand-ring); }
    .mic { flex: none; }
    .mic.listening { border-color: var(--danger); background: var(--danger-bg); animation: mic-pulse 1.4s ease-in-out infinite; }
    @keyframes mic-pulse {
      0%, 100% { box-shadow: 0 0 0 0 var(--danger-bg); }
      50% { box-shadow: 0 0 0 6px transparent; }
    }

    .answer {
      margin-top: 1rem; padding: 0.9rem 1.1rem; border-radius: var(--radius-sm);
      background: var(--raised); animation: rise-in 0.25s ease both;
    }
    .answer.ungrounded { background: var(--warn-bg); }
    .answer-text { white-space: pre-wrap; }
    .sources { display: flex; flex-wrap: wrap; gap: 0.4rem; align-items: center; margin-top: 0.7rem; font-size: 0.85rem; }

    .history-item { padding: 0.7rem 0; border-top: 1px solid var(--line); }
    .history-item:first-of-type { border-top: none; }
    .history-q { font-weight: 600; margin-bottom: 0.25rem; }
    .history-a { color: var(--ink-soft); white-space: pre-wrap; }
    .history-a.ungrounded { font-style: italic; }
    .small { font-size: 0.8rem; margin-top: 0.25rem; }
  `,
})
export class PortalAskPage {
  private readonly api = inject(PortalKnowledgeApi);
  protected readonly speech = inject(SpeechService);
  private readonly i18n = inject(I18n);

  protected readonly courses = signal<AskableCourse[] | null>(null);
  protected readonly courseId = signal<string | null>(null);
  protected readonly question = signal('');
  protected readonly result = signal<AskResult | null>(null);
  protected readonly history = signal<AskResult[] | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  private dictationBase = '';

  protected get questionValue(): string { return this.question(); }
  protected set questionValue(value: string) {
    this.question.set(value);
    if (this.speech.listening()) this.dictationBase = value;
  }

  constructor() {
    inject(DestroyRef).onDestroy(() => this.speech.abort());
    effect(() => {
      const interim = this.speech.interim();
      if (this.speech.listening() && interim)
        this.question.set(this.join(this.dictationBase, interim));
    });
    this.api.courses().subscribe((list) => {
      this.courses.set(list);
      const first = list.find((c) => c.hasMaterials);
      if (first) this.courseId.set(first.courseId);
    });
    this.api.history().subscribe((items) => this.history.set(items));
  }

  protected toggleMic(): void {
    if (this.speech.listening()) {
      this.speech.stop();
      return;
    }
    this.dictationBase = this.question();
    this.speech.start(this.i18n.lang() === 'ar' ? 'ar-EG' : 'en-US', (final) => {
      this.dictationBase = this.join(this.dictationBase, final);
      this.question.set(this.dictationBase);
    });
  }

  private join(base: string, text: string): string {
    return base.length === 0 || base.endsWith(' ') ? base + text : `${base} ${text}`;
  }

  protected onKeydown(event: KeyboardEvent): void {
    if (event.isComposing) return;
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault();
      this.ask();
    }
  }

  protected ask(): void {
    const courseId = this.courseId();
    const question = this.question().trim();
    if (!courseId || !question || this.busy()) return;
    if (this.speech.listening()) this.speech.abort();
    this.dictationBase = '';
    this.busy.set(true);
    this.error.set(null);
    this.result.set(null);
    this.api.ask(courseId, question).subscribe({
      next: (result) => {
        this.busy.set(false);
        this.result.set(result);
        this.question.set('');
        this.history.update((items) => [result, ...(items ?? [])]);
      },
      error: (response: HttpErrorResponse) => {
        this.busy.set(false);
        const problem = response.error as ApiProblem | null;
        this.error.set(
          response.status === 429
            ? this.i18n.t('assistant.rateLimited')
            : problem?.detail ?? this.i18n.t('common.error'));
      },
    });
  }
}
