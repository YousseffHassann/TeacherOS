import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { I18n, TPipe } from '../core/i18n';
import { ApiProblem } from '../core/models';
import { MyRematch, RematchApi, RematchCourse, RematchQuestion, RematchSet, nextQuestion } from '../core/rematch';
import { MathText } from '../features/science/math-text';

const problemText = (response: HttpErrorResponse, fallback: string) => {
  const problem = response.error as ApiProblem | null;
  return problem?.detail ?? problem?.title ?? fallback;
};

/** Rematch home: each course with the topics a round would practise, plus recent rounds. */
@Component({
  selector: 'app-portal-rematch',
  imports: [DatePipe, TPipe],
  template: `
    <div class="page-head">
      <div>
        <h1>🎯 {{ 'rematch.title' | t }}</h1>
        <p class="muted">{{ 'rematch.intro' | t }}</p>
      </div>
    </div>

    @if (data(); as d) {
      @if (d.courses.length && !d.courses[0].earnsXp) {
        <div class="alert alert-ok">{{ 'rematch.xpDone' | t }}</div>
      }
      <div class="courses">
        @for (c of d.courses; track c.courseId) {
          <section class="card course">
            <h3>{{ c.courseTitle }}</h3>
            @if (c.openSetId || c.focusTopics.length) {
              <div class="chips">
                @for (topic of c.focusTopics; track topic) { <span class="chip">{{ topic }}</span> }
              </div>
              <button class="btn" type="button" [disabled]="busy() === c.courseId" (click)="start(c)">
                @if (c.openSetId) {
                  {{ 'rematch.continue' | t }} · {{ c.openAnswered }}/{{ c.openTotal }}
                } @else {
                  {{ 'rematch.start' | t }}
                }
              </button>
              @if (errors()[c.courseId]; as message) { <p class="error">{{ message }}</p> }
            } @else {
              <p class="muted">{{ 'rematch.nothingYet' | t }}</p>
            }
          </section>
        } @empty {
          <div class="card muted">{{ 'rematch.noCourses' | t }}</div>
        }
      </div>

      @if (d.recent.length) {
        <h2 class="recent-head">{{ 'rematch.recent' | t }}</h2>
        <div class="card recent">
          @for (r of d.recent; track r.setId) {
            <div class="recent-row">
              <span class="score" [class.good]="r.correctCount * 10 >= r.questionCount * 7">{{ r.correctCount }}/{{ r.questionCount }}</span>
              <span class="recent-main">
                <strong>{{ r.topics.join(' · ') }}</strong>
                <span class="muted small">{{ r.courseTitle }} · {{ r.completedAtUtc | date: 'mediumDate' }}</span>
              </span>
              @if (r.xpAwarded) { <span class="xp">+{{ r.xpAwarded }} XP</span> }
            </div>
          }
        </div>
      }
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .courses { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 260px), 1fr)); gap: 1rem; }
    .course { display: grid; gap: 0.7rem; align-content: start; }
    .course h3 { margin: 0; }
    .course .btn { justify-self: start; }
    .chips { display: flex; flex-wrap: wrap; gap: 0.35rem; }
    .chip { background: var(--warn-bg); color: var(--warn); border-radius: 999px; padding: 0.15rem 0.6rem; font-size: 0.82rem; font-weight: 600; }
    .error { color: var(--danger); margin: 0; font-size: 0.88rem; }
    .recent-head { margin: 1.6rem 0 0.6rem; font-size: 1.1rem; }
    .recent { display: grid; gap: 0; padding-block: 0.3rem; }
    .recent-row { display: flex; align-items: center; gap: 0.8rem; padding: 0.6rem 0; border-bottom: 1px solid var(--line); }
    .recent-row:last-child { border-bottom: none; }
    .recent-main { display: grid; flex: 1; min-width: 0; }
    .score { min-width: 3rem; font-weight: 800; color: var(--warn); }
    .score.good { color: var(--ok); }
    .xp { font-weight: 700; color: var(--brand); white-space: nowrap; }
    .small { font-size: 0.82rem; }
  `,
})
export class PortalRematchPage {
  private readonly api = inject(RematchApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);

  protected readonly data = signal<MyRematch | null>(null);
  protected readonly busy = signal<string | null>(null);
  protected readonly errors = signal<Record<string, string>>({});

  constructor() {
    this.api.mine().subscribe((d) => this.data.set(d));
  }

  start(course: RematchCourse): void {
    this.busy.set(course.courseId);
    this.errors.update((e) => ({ ...e, [course.courseId]: '' }));
    this.api.start(course.courseId).subscribe({
      next: (set) => void this.router.navigate(['/portal/rematch', set.id]),
      error: (response: HttpErrorResponse) => {
        this.busy.set(null);
        this.errors.update((e) => ({ ...e, [course.courseId]: problemText(response, this.i18n.t('common.error')) }));
      },
    });
  }
}

/** One round: a question at a time, instant feedback, then the result. */
@Component({
  selector: 'app-portal-rematch-play',
  imports: [FormsModule, RouterLink, TPipe, MathText],
  template: `
    @if (set(); as s) {
      <div class="play-head">
        <a routerLink="/portal/rematch" class="muted">← {{ 'rematch.title' | t }}</a>
        <span class="muted">{{ s.courseTitle }}</span>
      </div>
      <div class="progress" role="progressbar" [attr.aria-valuenow]="s.answeredCount" aria-valuemin="0" [attr.aria-valuemax]="s.questionCount">
        <span [style.width.%]="(s.answeredCount / s.questionCount) * 100"></span>
      </div>
      @if (error()) { <div class="alert alert-danger">{{ error() }}</div> }

      @if (shown(); as q) {
        <section class="card question">
          <div class="q-meta">
            <span>{{ 'rematch.question' | t }} {{ q.sortOrder + 1 }} / {{ s.questionCount }}</span>
            <span class="chip">{{ q.topicName }}</span>
          </div>
          <div class="q-text"><app-math-text [text]="q.questionText" /></div>

          @switch (q.questionType) {
            @case ('Mcq') {
              <div class="options">
                @for (o of q.options; track o.id) {
                  <button type="button" class="option" [disabled]="q.answered || busy()"
                          [class.right]="q.answered && o.id === q.correctOptionId"
                          [class.wrong]="q.answered && o.id === q.selectedOptionId && !q.isCorrect"
                          (click)="answer(q, o.id, null)">
                    <app-math-text [text]="o.text" />
                  </button>
                }
              </div>
            }
            @case ('TrueFalse') {
              <div class="options two">
                @for (v of tf; track v) {
                  <button type="button" class="option" [disabled]="q.answered || busy()"
                          [class.right]="q.answered && v === q.correctAnswer"
                          [class.wrong]="q.answered && v === q.answerText && !q.isCorrect"
                          (click)="answer(q, null, v)">
                    {{ (v === 'true' ? 'sportal.trueOpt' : 'sportal.falseOpt') | t }}
                  </button>
                }
              </div>
            }
            @case ('ShortAnswer') {
              <form class="typed" (ngSubmit)="answer(q, null, typed)">
                <input name="typed" [(ngModel)]="typed" [disabled]="q.answered || busy()" maxlength="2000" dir="auto"
                       [placeholder]="'rematch.typeAnswer' | t" [attr.aria-label]="'rematch.typeAnswer' | t" />
                @if (!q.answered) {
                  <button class="btn" type="submit" [disabled]="!typed.trim() || busy()">{{ 'rematch.check' | t }}</button>
                }
              </form>
            }
          }

          @if (q.answered) {
            <div class="feedback" [class.ok]="q.isCorrect" role="status">
              <strong>{{ (q.isCorrect ? 'rematch.right' : 'rematch.notQuite') | t }}</strong>
              @if (!q.isCorrect && q.questionType === 'ShortAnswer' && q.correctAnswer) {
                <span>{{ 'rematch.answerWas' | t }} <app-math-text [text]="q.correctAnswer" /></span>
              }
              @if (q.explanation) { <span class="explain"><app-math-text [text]="q.explanation" /></span> }
            </div>
            <button class="btn next" type="button" (click)="advance()">
              {{ (s.status === 'Completed' ? 'rematch.seeResult' : 'rematch.next') | t }}
            </button>
          }
        </section>
      } @else if (s.status === 'Completed') {
        <section class="card result">
          <p class="big">{{ s.correctCount * 10 >= s.questionCount * 7 ? '🏆' : '💪' }}</p>
          <h2>{{ s.correctCount }} / {{ s.questionCount }}</h2>
          <p class="muted">{{ (s.correctCount * 10 >= s.questionCount * 7 ? 'rematch.greatJob' : 'rematch.keepGoing') | t }}</p>
          @if (s.xpAwarded) {
            <p class="xp">+{{ s.xpAwarded }} XP</p>
          } @else {
            <p class="muted small">{{ 'rematch.noXpToday' | t }}</p>
          }
          <div class="by-topic">
            @for (t of byTopic(); track t.name) {
              <span><strong>{{ t.name }}</strong> {{ t.right }}/{{ t.total }}</span>
            }
          </div>
          <div class="result-actions">
            <button class="btn" type="button" [disabled]="busy()" (click)="again(s)">{{ 'rematch.again' | t }}</button>
            <a class="btn btn-outline" routerLink="/portal/rematch">{{ 'rematch.done' | t }}</a>
          </div>
        </section>
      }
    } @else if (error()) {
      <div class="alert alert-danger">{{ error() }}</div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    :host { display: block; max-width: 720px; margin-inline: auto; }
    .play-head { display: flex; justify-content: space-between; gap: 1rem; margin-bottom: 0.6rem; }
    .progress { height: 0.45rem; background: var(--raised); border-radius: 999px; overflow: hidden; margin-bottom: 1rem; }
    .progress span { display: block; height: 100%; background: var(--brand); transition: width 0.3s ease; }
    .question { display: grid; gap: 1rem; }
    .q-meta { display: flex; justify-content: space-between; align-items: center; gap: 0.6rem; color: var(--ink-soft); font-size: 0.88rem; }
    .chip { background: var(--brand-soft); color: var(--brand); border-radius: 999px; padding: 0.15rem 0.6rem; font-weight: 600; }
    .q-text { font-size: 1.15rem; font-weight: 600; line-height: 1.5; }
    .options { display: grid; gap: 0.6rem; }
    .options.two { grid-template-columns: 1fr 1fr; }
    .option { font: inherit; font-size: 1rem; text-align: start; padding: 0.85rem 1rem; border-radius: var(--radius-sm);
      border: 2px solid var(--line-strong); background: var(--card); color: var(--ink); cursor: pointer; }
    .option:hover:not(:disabled) { border-color: var(--brand); background: var(--brand-soft); }
    .option:disabled { cursor: default; }
    .option.right { border-color: var(--ok); background: var(--ok-bg); }
    .option.wrong { border-color: var(--danger); background: var(--danger-bg); }
    .typed { display: flex; gap: 0.6rem; }
    .typed input { flex: 1; min-width: 0; font: inherit; font-size: 1rem; padding: 0.7rem 0.85rem;
      border: 2px solid var(--line-strong); border-radius: var(--radius-sm); background: var(--card); color: var(--ink); }
    .feedback { display: grid; gap: 0.35rem; padding: 0.8rem 1rem; border-radius: var(--radius-sm); background: var(--danger-bg); }
    .feedback strong { color: var(--danger); }
    .feedback.ok { background: var(--ok-bg); }
    .feedback.ok strong { color: var(--ok); }
    .explain { color: var(--ink-soft); }
    .next { justify-self: end; }
    .result { text-align: center; display: grid; gap: 0.4rem; justify-items: center; padding-block: 2rem; }
    .result h2 { margin: 0; font-size: 2.2rem; }
    .big { font-size: 3rem; margin: 0; }
    .xp { font-size: 1.3rem; font-weight: 800; color: var(--brand); margin: 0.2rem 0; }
    .small { font-size: 0.85rem; }
    .by-topic { display: flex; flex-wrap: wrap; justify-content: center; gap: 0.4rem 1rem; margin: 0.4rem 0 0.8rem; }
    .result-actions { display: flex; gap: 0.6rem; flex-wrap: wrap; justify-content: center; }
  `,
})
export class PortalRematchPlayPage {
  readonly id = input.required<string>();

  private readonly api = inject(RematchApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);

  protected readonly tf = ['true', 'false'] as const;
  protected readonly set = signal<RematchSet | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  /** The question on screen: the next unanswered one, or the one just answered until "Next". */
  private readonly showingId = signal<string | null>(null);
  protected typed = '';

  protected readonly shown = computed(() => {
    const s = this.set();
    if (!s) return null;
    return s.questions.find((q) => q.id === this.showingId()) ?? null;
  });

  protected readonly byTopic = computed(() => {
    const totals = new Map<string, { name: string; right: number; total: number }>();
    for (const q of this.set()?.questions ?? []) {
      const row = totals.get(q.topicName) ?? { name: q.topicName, right: 0, total: 0 };
      row.total++;
      if (q.isCorrect) row.right++;
      totals.set(q.topicName, row);
    }
    return [...totals.values()];
  });

  constructor() {
    effect(() => {
      const setId = this.id();
      this.set.set(null);
      this.error.set(null);
      this.api.get(setId).subscribe({
        next: (s) => {
          this.set.set(s);
          this.showingId.set(nextQuestion(s)?.id ?? null);
        },
        error: (response: HttpErrorResponse) => this.error.set(problemText(response, this.i18n.t('common.error'))),
      });
    });
  }

  answer(question: RematchQuestion, selectedOptionId: string | null, answerText: string | null): void {
    const s = this.set();
    if (!s || question.answered || this.busy()) return;
    if (question.questionType === 'ShortAnswer' && !answerText?.trim()) return;
    this.busy.set(true);
    this.error.set(null);
    this.api.answer(s.id, { questionId: question.id, selectedOptionId, answerText }).subscribe({
      next: (fresh) => {
        this.set.set(fresh);
        this.busy.set(false);
      },
      error: (response: HttpErrorResponse) => {
        this.busy.set(false);
        this.error.set(problemText(response, this.i18n.t('common.error')));
      },
    });
  }

  advance(): void {
    const s = this.set();
    if (!s) return;
    this.typed = '';
    this.showingId.set(nextQuestion(s)?.id ?? null);
  }

  again(s: RematchSet): void {
    this.busy.set(true);
    this.api.start(s.courseId).subscribe({
      next: (fresh) => {
        this.busy.set(false);
        void this.router.navigate(['/portal/rematch', fresh.id]);
      },
      error: (response: HttpErrorResponse) => {
        this.busy.set(false);
        this.error.set(problemText(response, this.i18n.t('common.error')));
      },
    });
  }
}
