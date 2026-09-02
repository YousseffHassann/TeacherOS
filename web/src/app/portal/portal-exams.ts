import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnDestroy, effect, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { ExamsApi, StudentPortalApi, mediaUrl } from '../core/api.services';
import { DialogService } from '../core/dialog';
import { I18n, TPipe } from '../core/i18n';
import { ApiProblem, Attempt, AttemptResult, AttemptReview, MyExam } from '../core/models';

@Component({
  selector: 'app-portal-exams',
  imports: [DatePipe, RouterLink, TPipe],
  template: `
    <h1>{{ 'sportal.myExams' | t }}</h1>

    @if (exams(); as list) {
      @for (exam of list; track exam.id) {
        <div class="card exam">
          <div>
            <h3>{{ exam.title }}</h3>
            <p class="muted small">
              {{ exam.courseTitle }} · {{ exam.durationMinutes }} {{ 'exams.duration' | t }}
              · {{ exam.questionCount }} {{ 'exams.questions' | t }} ({{ exam.maxScore }})
              @if (exam.availableToUtc) { · {{ 'exams.availableTo' | t }} {{ exam.availableToUtc | date: 'medium' }} }
            </p>
            @if (exam.lessonTitle) {
              <p class="muted small">
                🔗 {{ exam.lessonTitle }} · {{ 'sportal.passMark' | t }}: {{ exam.passPercent }}%
              </p>
            }
          </div>
          <div class="e-side">
            @switch (exam.myStatus) {
              @case ('NotStarted') {
                @if (exam.requiresVideoWatch) {
                  <a class="btn btn-outline" [routerLink]="['/portal/lessons', exam.lessonId]">
                    🔒 {{ 'sportal.watchVideosFirst' | t }}
                  </a>
                } @else {
                  <a class="btn" [routerLink]="['/portal/exams', exam.id, 'take']">{{ 'sportal.startExam' | t }}</a>
                }
              }
              @case ('InProgress') {
                <a class="btn" [routerLink]="['/portal/exams', exam.id, 'take']">{{ 'sportal.resumeExam' | t }}</a>
              }
              @case ('Submitted') {
                <span class="badge badge-warn">{{ 'exams.pending' | t }}</span>
              }
              @case ('Graded') {
                <span class="score">{{ exam.totalScore }} / {{ exam.maxScore }}</span>
                @if (exam.lessonTitle && exam.passed === true) {
                  <span class="badge badge-ok">{{ 'sportal.passedBadge' | t }}</span>
                } @else if (exam.lessonTitle && exam.passed === false) {
                  <span class="badge badge-warn">{{ 'sportal.failedBadge' | t }}</span>
                } @else {
                  <span class="badge badge-ok">{{ 'sportal.status.Graded' | t }}</span>
                }
                @if (exam.canRetake) {
                  @if (exam.requiresVideoWatch) {
                    <a class="btn btn-outline" [routerLink]="['/portal/lessons', exam.lessonId]">
                      🔒 {{ 'sportal.watchVideosFirst' | t }}
                    </a>
                  } @else {
                    <a class="btn" [routerLink]="['/portal/exams', exam.id, 'take']">{{ 'sportal.retakeExam' | t }}</a>
                  }
                }
                @if (exam.canReview) {
                  <a class="btn btn-outline" [routerLink]="['/portal/exams', exam.id, 'review']">{{ 'exams.review' | t }}</a>
                }
              }
            }
          </div>
        </div>
      } @empty {
        <p class="muted">{{ 'exams.empty' | t }}</p>
      }
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .exam { margin-top: 0.8rem; display: flex; justify-content: space-between; align-items: center; gap: 1rem; flex-wrap: wrap; }
    .exam h3 { margin: 0; }
    .small { font-size: 0.85rem; margin: 0.2rem 0 0; }
    .e-side { display: flex; align-items: center; gap: 0.7rem; }
    .score { font-weight: 750; color: var(--brand); font-size: 1.1rem; }
  `,
})
export class PortalExamsPage {
  private readonly api = inject(StudentPortalApi);
  protected readonly exams = signal<MyExam[] | null>(null);

  constructor() {
    this.api.exams().subscribe((list) => this.exams.set(list));
  }
}

@Component({
  selector: 'app-portal-exam-review',
  imports: [RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'exams.reviewTitle' | t }}</h1>
      <a class="btn btn-outline" routerLink="/portal/exams">{{ 'common.back' | t }}</a>
    </div>

    @if (review(); as r) {
      <p class="muted score-line">{{ 'sportal.yourScore' | t }}: {{ r.summary.totalScore }}</p>
      @for (answer of r.answers; track answer.questionId; let qi = $index) {
        <div class="card review-answer" [class.correct]="answer.isCorrect === true" [class.incorrect]="answer.isCorrect === false">
          <div class="answer-head">
            <strong>{{ qi + 1 }}. {{ answer.questionText }}</strong>
            @if (answer.isCorrect === true) {
              <span class="badge badge-ok">{{ 'exams.correct' | t }}</span>
            } @else if (answer.isCorrect === false) {
              <span class="badge badge-danger">{{ 'sportal.incorrect' | t }}</span>
            }
          </div>
          @if (answer.images.length) {
            <div class="q-images">
              @for (img of answer.images; track img.id) {
                <img class="q-image" [src]="mediaUrl(img.url)" [alt]="img.caption ?? ''" draggable="false" />
              }
            </div>
          }
          <p><span class="muted">{{ 'sportal.yourAnswer' | t }}:</span> {{ answer.selectedOptionText ?? answer.answerText ?? '—' }}</p>
          @if (answer.correctAnswer) {
            <p><span class="muted">{{ 'exams.correctAnswer' | t }}:</span> {{ answer.correctAnswer }}</p>
          }
          @if (answer.teacherComment) {
            <p><span class="muted">{{ 'sportal.teacherFeedback' | t }}:</span> {{ answer.teacherComment }}</p>
          }
        </div>
      }
    } @else if (error()) {
      <div class="alert alert-danger">{{ error() }}</div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .score-line { margin-top: -0.5rem; }
    .review-answer { margin-bottom: 0.8rem; border-inline-start: 4px solid var(--line); }
    .review-answer.correct { border-inline-start-color: var(--ok); }
    .review-answer.incorrect { border-inline-start-color: var(--danger); }
    .answer-head { display: flex; align-items: center; justify-content: space-between; gap: 0.8rem; flex-wrap: wrap; }
    .review-answer p { margin: 0.55rem 0 0; white-space: pre-wrap; }
    .q-images { display: flex; flex-wrap: wrap; gap: 0.5rem; margin-top: 0.55rem; }
    .q-image { display: block; max-height: 220px; max-width: 100%; object-fit: contain;
               border: 1px solid var(--line); border-radius: 8px; }
  `,
})
export class PortalExamReviewPage {
  readonly id = input.required<string>();

  private readonly api = inject(ExamsApi);
  private readonly i18n = inject(I18n);
  protected readonly mediaUrl = mediaUrl;
  protected readonly review = signal<AttemptReview | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      this.review.set(null);
      this.error.set(null);
      this.api.reviewMyAttempt(this.id()).subscribe({
        next: (review) => this.review.set(review),
        error: (response: HttpErrorResponse) => {
          const problem = response.error as ApiProblem | null;
          this.error.set(problem?.detail ?? this.i18n.t('common.error'));
        },
      });
    });
  }
}

@Component({
  selector: 'app-portal-exam-take',
  imports: [FormsModule, RouterLink, TPipe],
  template: `
    @if (result(); as r) {
      <div class="card done-card">
        <h1>{{ 'sportal.examDone' | t }} 🎉</h1>
        <p class="final-score">{{ 'sportal.yourScore' | t }}: <strong>{{ r.totalScore }} / {{ r.maxScore }}</strong></p>
        @if (r.pendingManualGrading) {
          <div class="alert alert-warn">{{ 'sportal.pendingGrading' | t }}</div>
        }
        <a class="btn" routerLink="/portal/exams">{{ 'common.back' | t }}</a>
      </div>
    } @else if (attempt(); as a) {
      <div class="page-head sticky">
        <h1>{{ a.examTitle }}</h1>
        <div class="timer" [class.urgent]="secondsLeft() < 120">
          ⏱ {{ 'sportal.timeLeft' | t }}: {{ timeLeft() }}
        </div>
      </div>

      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      @for (question of a.questions; track question.id; let qi = $index) {
        <div class="card question">
          <div class="q-title">
            <strong>{{ qi + 1 }}. {{ question.questionText }}</strong>
            <span class="muted">({{ question.points }})</span>
          </div>

          @if (question.images.length) {
            <div class="q-images">
              @for (img of question.images; track img.id) {
                <img class="q-image" [src]="mediaUrl(img.url)" [alt]="img.caption ?? ''" draggable="false" />
              }
            </div>
          }

          @switch (question.questionType) {
            @case ('Mcq') {
              @for (option of question.options; track option.id) {
                <label class="option">
                  <input type="radio" [name]="question.id" [value]="option.id"
                         [checked]="answers[question.id]?.selectedOptionId === option.id"
                         (change)="answers[question.id] = { selectedOptionId: option.id, answerText: null }" />
                  {{ option.optionText }}
                </label>
              }
            }
            @case ('TrueFalse') {
              <label class="option">
                <input type="radio" [name]="question.id" value="true"
                       [checked]="answers[question.id]?.answerText === 'true'"
                       (change)="answers[question.id] = { answerText: 'true', selectedOptionId: null }" />
                {{ 'sportal.trueOpt' | t }}
              </label>
              <label class="option">
                <input type="radio" [name]="question.id" value="false"
                       [checked]="answers[question.id]?.answerText === 'false'"
                       (change)="answers[question.id] = { answerText: 'false', selectedOptionId: null }" />
                {{ 'sportal.falseOpt' | t }}
              </label>
            }
            @case ('ShortAnswer') {
              <input class="text-answer" [ngModel]="answers[question.id]?.answerText"
                     (ngModelChange)="answers[question.id] = { answerText: $event, selectedOptionId: null }" />
            }
            @case ('Essay') {
              <textarea class="text-answer" rows="5" [ngModel]="answers[question.id]?.answerText"
                        (ngModelChange)="answers[question.id] = { answerText: $event, selectedOptionId: null }"></textarea>
            }
          }
        </div>
      }

      <div class="submit-row">
        <button class="btn" [disabled]="busy()" (click)="submit()">{{ 'sportal.submitExam' | t }}</button>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .sticky { position: sticky; top: 0; background: var(--bg); padding: 0.6rem 0; z-index: 5; }
    .timer { font-weight: 700; font-size: 1.05rem; background: var(--card); border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.9rem; }
    .timer.urgent { color: var(--danger); border-color: var(--danger); }
    .question { margin-bottom: 0.9rem; display: grid; gap: 0.5rem; }
    .q-title { display: flex; gap: 0.5rem; align-items: baseline; }
    .q-images { display: flex; flex-wrap: wrap; gap: 0.5rem; }
    .q-image { display: block; max-height: 220px; max-width: 100%; object-fit: contain;
               border: 1px solid var(--line); border-radius: 8px; }
    .option { display: flex; align-items: center; gap: 0.6rem; padding: 0.45rem 0.6rem; border: 1px solid var(--line); border-radius: 8px; cursor: pointer; }
    .option:hover { border-color: var(--brand); }
    .text-answer { border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.75rem; width: 100%; font-family: inherit; }
    .submit-row { display: flex; justify-content: flex-end; margin: 1rem 0 2rem; }
    .done-card { max-width: 480px; text-align: center; display: grid; gap: 0.8rem; justify-items: center; margin-top: 2rem; }
    .final-score { font-size: 1.3rem; }
  `,
})
export class PortalExamTakePage implements OnDestroy {
  readonly id = input.required<string>();

  private readonly api = inject(ExamsApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);
  private readonly dialog = inject(DialogService);

  protected readonly mediaUrl = mediaUrl;
  protected readonly attempt = signal<Attempt | null>(null);
  protected readonly result = signal<AttemptResult | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly secondsLeft = signal(0);
  protected answers: Record<string, { answerText: string | null; selectedOptionId: string | null }> = {};

  private timer?: ReturnType<typeof setInterval>;

  constructor() {
    effect(() => {
      const examId = this.id();
      this.api.start(examId).subscribe({
        next: (attempt) => {
          this.attempt.set(attempt);
          this.startTimer(new Date(attempt.deadlineUtc).getTime());
        },
        error: (response: HttpErrorResponse) => {
          const problem = response.error as ApiProblem | null;
          void this.dialog
            .alert({ message: problem?.detail ?? this.i18n.t('common.error') })
            .then(() => this.router.navigateByUrl('/portal/exams'));
        },
      });
    });
  }

  protected timeLeft(): string {
    const total = this.secondsLeft();
    const minutes = Math.floor(total / 60).toString().padStart(2, '0');
    const seconds = (total % 60).toString().padStart(2, '0');
    return `${minutes}:${seconds}`;
  }

  async submit(confirmFirst = true): Promise<void> {
    if (confirmFirst && !(await this.dialog.confirm({ message: this.i18n.t('sportal.confirmSubmit') }))) return;
    // The countdown keeps ticking while the confirm dialog is open — if it hit
    // zero and auto-submitted meanwhile, don't submit a second time.
    if (this.busy() || this.result()) return;
    this.busy.set(true);

    const payload = Object.entries(this.answers).map(([questionId, answer]) => ({
      questionId,
      answerText: answer.answerText,
      selectedOptionId: answer.selectedOptionId,
    }));

    this.api.submitAttempt(this.id(), payload).subscribe({
      next: (result) => {
        clearInterval(this.timer);
        this.result.set(result);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Submission failed.');
        this.busy.set(false);
      },
    });
  }

  private startTimer(deadlineMs: number): void {
    const tick = () => {
      const left = Math.max(0, Math.floor((deadlineMs - Date.now()) / 1000));
      this.secondsLeft.set(left);
      if (left === 0 && this.attempt() && !this.result() && !this.busy()) {
        // Time is up: auto-submit whatever is answered (server allows a small grace window).
        this.submit(false);
      }
    };
    tick();
    this.timer = setInterval(tick, 1000);
  }

  ngOnDestroy(): void {
    clearInterval(this.timer);
  }
}
