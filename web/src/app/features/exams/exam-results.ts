import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ExamsApi, mediaUrl } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { AiGradingResult, AnswerReview, ApiProblem, AttemptReview, ExamResults } from '../../core/models';
import { AnswerPhotos } from '../science/answer-photos';
import { MathText } from '../science/math-text';
import { StructuredAnswer, isStructured } from '../science/structured-answer';
import { ExamForecastCard } from './exam-forecast';

/**
 * Results analytics + grading of subjective answers. Essays with a model answer are scored by
 * the AI (in the background after each submission, or on demand here); such scores show as
 * "AI graded · review" until the teacher saves or confirms them — saving is the review.
 */
@Component({
  selector: 'app-exam-results',
  imports: [ResponsiveTable, RouterLink, DatePipe, FormsModule, TPipe, MathText, StructuredAnswer, AnswerPhotos, ExamForecastCard],
  template: `
    @if (results(); as r) {
      <div class="page-head">
        <div>
          <h1>{{ r.title }}</h1>
          <p class="muted">{{ 'exams.results' | t }} · {{ 'assign.maxScore' | t }}: {{ r.maxScore }}</p>
        </div>
        <div class="head-actions">
          <a class="btn btn-outline" [routerLink]="['/exams', r.examId, 'edit']">{{ 'common.edit' | t }}</a>
          <a class="btn btn-outline" routerLink="/exams">{{ 'common.back' | t }}</a>
        </div>
      </div>

      <div class="stats">
        <div class="card stat"><div class="stat-value">{{ r.attemptCount }}</div><div class="muted">{{ 'exams.attempts' | t }}</div></div>
        <div class="card stat"><div class="stat-value">{{ r.submittedCount }}</div><div class="muted">{{ 'exams.submittedCount' | t }}</div></div>
        <div class="card stat"><div class="stat-value">{{ r.averageScore ?? '—' }}</div><div class="muted">{{ 'exams.avgScore' | t }}</div></div>
        <div class="card stat"><div class="stat-value">{{ r.highestScore ?? '—' }}</div><div class="muted">{{ 'exams.highScore' | t }}</div></div>
      </div>

      <app-exam-forecast [examId]="r.examId" />

      @if (hasEssays()) {
        <div class="card section ai-panel">
          <div class="ai-row">
            <button class="btn" [disabled]="aiBusy() || !aiGradable()" (click)="aiGradeExam()">
              {{ (aiBusy() ? 'exams.aiGrading' : 'exams.aiGrade') | t }}
            </button>
            <label class="check">
              <input type="checkbox" [(ngModel)]="regradeAi" [disabled]="aiBusy()" />
              {{ 'exams.aiRegrade' | t }}
            </label>
          </div>
          @if (!aiGradable()) {
            <p class="muted small">{{ 'exams.aiNoModelAnswers' | t }}</p>
          }
          @if (aiMessage(); as message) {
            <div class="alert" [class.alert-ok]="!aiError()" [class.alert-danger]="aiError()">{{ message }}</div>
          }
        </div>
      }

      <div class="card section">
        <h3>{{ 'exams.attempts' | t }}</h3>
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'parents.student' | t }}</th>
              <th>{{ 'attendance.date' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th>{{ 'exams.total' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (attempt of r.attempts; track attempt.attemptId) {
              <tr>
                <td>{{ i18n.name(attempt.studentName, attempt.studentNameAr) }}</td>
                <td>{{ attempt.submittedAtUtc ? (attempt.submittedAtUtc | date: 'medium') : '—' }}</td>
                <td class="status-cell">
                  <span class="badge"
                        [class.badge-ok]="attempt.status === 'Graded'"
                        [class.badge-warn]="attempt.status === 'Submitted'"
                        [class.badge-off]="attempt.status === 'InProgress'">
                    {{ 'attempt.' + attempt.status | t }}
                  </span>
                  @if (attempt.aiGradesAwaitingReview > 0) {
                    <span class="badge badge-ai">✨ {{ toReviewLabel(attempt.aiGradesAwaitingReview) }}</span>
                  }
                </td>
                <td>{{ attempt.totalScore ?? '—' }} / {{ r.maxScore }}</td>
                <td>
                  @if (attempt.status !== 'InProgress') {
                    <button class="btn btn-outline btn-small" (click)="review(attempt.attemptId)">
                      {{ 'exams.review' | t }}
                    </button>
                  }
                </td>
              </tr>
            } @empty {
              <tr><td colspan="5" class="muted">{{ 'exams.empty' | t }}</td></tr>
            }
          </tbody>
        </table>
      </div>

      @if (attempt(); as a) {
        <div class="card section">
          <div class="review-head">
            <h3>{{ 'exams.reviewTitle' | t }} — {{ i18n.name(a.summary.studentName, a.summary.studentNameAr) }}
              <span class="muted">({{ a.summary.totalScore ?? 0 }} / {{ r.maxScore }})</span>
            </h3>
            @if (aiGradable()) {
              <button class="btn btn-outline btn-small" [disabled]="aiBusy() || busy()" (click)="aiGradeAttempt(a)">
                {{ (aiBusy() ? 'exams.aiGrading' : 'exams.aiGradeAttempt') | t }}
              </button>
            }
          </div>
          @for (answer of a.answers; track answer.questionId) {
            <div class="answer"
                 [class.pending]="answer.awardedPoints === null"
                 [class.ai-review]="answer.gradedBy === 'Ai'">
              <div class="answer-head">
                <strong><app-math-text [text]="answer.questionText" /></strong>
                <span class="muted">({{ answer.awardedPoints ?? '—' }} / {{ answer.points }})</span>
                @if (answer.isCorrect === true) { <span class="badge badge-ok">✓</span> }
                @else if (answer.isCorrect === false) { <span class="badge badge-danger">✗</span> }
                @else { <span class="badge badge-warn">{{ 'exams.pending' | t }}</span> }
                @if (answer.gradedBy === 'Ai') {
                  <span class="badge badge-ai">✨ {{ 'exams.aiGraded' | t }}</span>
                } @else if (answer.gradedBy === 'Teacher') {
                  <span class="badge badge-off">{{ 'exams.teacherGraded' | t }}</span>
                }
              </div>
              <!-- A Labeling answer shows its first figure itself, with the pins marked on it. -->
              @if (answer.images.length > (answer.questionType === 'Labeling' ? 1 : 0)) {
                <div class="q-images">
                  @for (img of answer.images; track img.id; let first = $first) {
                    @if (!(first && answer.questionType === 'Labeling')) {
                      <img class="q-image" [src]="mediaUrl(img.url)" [alt]="img.caption ?? ''" />
                    }
                  }
                </div>
              }
              @if (isStructured(answer.questionType)) {
                <app-structured-answer [answer]="answer" />
              } @else {
                <p class="student-answer"><app-math-text
                  [text]="answer.selectedOptionText ?? answer.answerText ?? (answer.answerPhotos?.length ? '' : '—')" /></p>
              }
              @if (answer.answerPhotos?.length) {
                <app-answer-photos [photos]="answer.answerPhotos!" />
                <!-- An essay the AI would have scored: say why this one is still waiting. -->
                @if (answer.awardedPoints === null && answer.questionType === 'Essay' && answer.correctAnswer) {
                  <p class="muted small">📷 {{ 'exams.photoAnswerNote' | t }}</p>
                }
              }
              @if (answer.correctAnswer && (answer.isCorrect === false || answer.questionType === 'Essay')) {
                <p class="muted small">
                  {{ (answer.questionType === 'Essay' ? 'exams.modelAnswer' : 'exams.correctAnswer') | t }}:
                  <app-math-text [text]="answer.correctAnswer" />
                </p>
              }
              @if (answer.aiFeedback) {
                <p class="ai-feedback small">
                  <strong>✨ {{ 'exams.aiFeedback' | t }}</strong>
                  @if (answer.gradedBy !== 'Ai' && answer.aiSuggestedPoints !== null) {
                    <span class="muted">({{ 'exams.aiSuggested' | t }}: {{ answer.aiSuggestedPoints }} / {{ answer.points }})</span>
                  }
                  <br />{{ answer.aiFeedback }}
                </p>
              }
              <!-- Everything but the single-choice kinds can be re-scored by hand: a drawing has no
                   other grader, and a teacher may accept a synonym on a typed label. -->
              @if (answer.questionType !== 'Mcq' && answer.questionType !== 'TrueFalse') {
                <div class="grade-inputs">
                  <label>
                    {{ 'exams.awardPoints' | t }} (0–{{ answer.points }})
                    <input type="number" min="0" [max]="answer.points" step="0.5"
                           [(ngModel)]="drafts[answer.questionId].points" />
                  </label>
                  <label class="comment">
                    {{ 'exams.comment' | t }}
                    <input type="text" [(ngModel)]="drafts[answer.questionId].comment" />
                  </label>
                  <button class="btn" [disabled]="drafts[answer.questionId].points === null || busy()"
                          (click)="gradeAnswer(a, answer)">
                    {{ (answer.gradedBy === 'Ai' ? 'exams.confirmScore' : 'exams.saveScore') | t }}
                  </button>
                </div>
              }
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
    .head-actions { display: flex; gap: 0.5rem; }
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 150px), 1fr)); gap: 1rem; margin-bottom: 1rem; }
    .stat-value { font-size: 1.8rem; font-weight: 750; }
    .section { margin-bottom: 1rem; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .ai-panel { display: grid; gap: 0.6rem; }
    .ai-row { display: flex; gap: 1rem; align-items: center; flex-wrap: wrap; }
    .check { display: flex; gap: 0.4rem; align-items: center; font-size: 0.9rem; color: var(--ink-soft); }
    .ai-panel .alert { margin: 0; }
    .status-cell { display: flex; gap: 0.4rem; align-items: center; flex-wrap: wrap; }
    .badge-ai { background: var(--brand-soft); color: var(--brand-strong); }
    .review-head { display: flex; justify-content: space-between; align-items: center; gap: 0.8rem; flex-wrap: wrap; }
    .review-head h3 { margin: 0; }
    .answer { border: 1px solid var(--line); border-radius: 8px; padding: 0.8rem 1rem; margin-top: 0.7rem; }
    .answer.pending { border-color: var(--warn); background: var(--warn-bg); }
    .answer.ai-review { border-color: var(--brand); background: var(--brand-soft); }
    .answer-head { display: flex; gap: 0.6rem; align-items: center; flex-wrap: wrap; }
    .q-images { display: flex; flex-wrap: wrap; gap: 0.5rem; margin-top: 0.4rem; }
    .q-image { display: block; max-height: 220px; max-width: 100%; object-fit: contain;
               border: 1px solid var(--line); border-radius: 8px; }
    .student-answer { margin: 0.4rem 0; white-space: pre-wrap; }
    .small { font-size: 0.82rem; }
    .ai-feedback { margin: 0.4rem 0; padding: 0.5rem 0.7rem; border-radius: 8px; background: var(--card);
                   border: 1px dashed var(--line); white-space: pre-wrap; }
    .grade-inputs { display: flex; gap: 0.8rem; align-items: end; flex-wrap: wrap; margin-top: 0.5rem; }
    .grade-inputs label { display: flex; flex-direction: column; gap: 0.25rem; font-size: 0.85rem; font-weight: 600; color: var(--ink-soft); }
    .grade-inputs input { border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.6rem; background: var(--card); }
    .grade-inputs .comment { flex: 1; min-width: 200px; }
  `,
})
export class ExamResultsPage {
  readonly id = input.required<string>();

  private readonly api = inject(ExamsApi);
  protected readonly i18n = inject(I18n);
  protected readonly mediaUrl = mediaUrl;
  protected readonly isStructured = isStructured;

  protected readonly results = signal<ExamResults | null>(null);
  protected readonly attempt = signal<AttemptReview | null>(null);
  protected readonly busy = signal(false);
  protected readonly aiBusy = signal(false);
  protected readonly aiMessage = signal<string | null>(null);
  protected readonly aiError = signal(false);
  protected regradeAi = false;
  protected drafts: Record<string, { points: number | null; comment: string | null }> = {};

  /** The exam has essay questions at all (shows the AI panel, possibly with a "add a model answer" hint). */
  protected readonly hasEssays = computed(() =>
    this.results()?.questionStats.some((q) => q.questionType === 'Essay') ?? false,
  );
  /** At least one essay question carries a model answer — the AI has something to grade against. */
  protected readonly aiGradable = computed(() =>
    this.results()?.questionStats.some((q) => q.hasModelAnswer) ?? false,
  );

  constructor() {
    effect(() => this.reload(this.id()));
  }

  review(attemptId: string): void {
    this.api.attempt(attemptId).subscribe((review) => this.apply(review));
  }

  gradeAnswer(review: AttemptReview, answer: AnswerReview): void {
    const draft = this.drafts[answer.questionId];
    if (draft.points === null) return;
    this.busy.set(true);
    this.api.gradeAnswer(review.summary.attemptId, answer.questionId, draft.points, draft.comment)
      .subscribe({
        next: (updated) => {
          this.apply(updated);
          this.reload(this.id()); // totals changed; refresh the attempt table too
        },
        error: () => this.busy.set(false),
      });
  }

  aiGradeExam(): void {
    this.aiBusy.set(true);
    this.aiMessage.set(null);
    this.api.aiGradeExam(this.id(), this.regradeAi).subscribe({
      next: (result) => {
        this.showAiResult(result);
        this.aiBusy.set(false);
        this.reload(this.id());
        const open = this.attempt();
        if (open) this.review(open.summary.attemptId);
      },
      error: (response: HttpErrorResponse) => this.showAiError(response),
    });
  }

  aiGradeAttempt(review: AttemptReview): void {
    this.aiBusy.set(true);
    this.aiMessage.set(null);
    this.api.aiGradeAttempt(review.summary.attemptId, this.regradeAi).subscribe({
      next: (updated) => {
        this.apply(updated);
        this.aiBusy.set(false);
        this.reload(this.id());
      },
      error: (response: HttpErrorResponse) => this.showAiError(response),
    });
  }

  protected toReviewLabel(count: number): string {
    return this.i18n.t('exams.aiToReview').replace('{n}', String(count));
  }

  private showAiResult(result: AiGradingResult): void {
    const parts: string[] = [];
    if (result.answersGraded === 0 && result.attemptsFailed === 0 && !result.error) {
      parts.push(this.i18n.t('exams.aiGradeNothing'));
    } else {
      parts.push(this.i18n.t('exams.aiGradeDone')
        .replace('{graded}', String(result.answersGraded))
        .replace('{attempts}', String(result.attemptsProcessed)));
    }
    if (result.answersSkipped > 0)
      parts.push(this.i18n.t('exams.aiGradeSkipped').replace('{n}', String(result.answersSkipped)));
    if (result.attemptsFailed > 0)
      parts.push(this.i18n.t('exams.aiGradeFailed').replace('{n}', String(result.attemptsFailed)));
    if (result.error) parts.push(result.error);
    this.aiError.set(result.attemptsFailed > 0 || !!result.error);
    this.aiMessage.set(parts.join(' '));
  }

  private showAiError(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    this.aiError.set(true);
    this.aiMessage.set(problem?.detail ?? problem?.title ?? 'AI grading failed.');
    this.aiBusy.set(false);
  }

  private apply(review: AttemptReview): void {
    this.attempt.set(review);
    for (const answer of review.answers) {
      this.drafts[answer.questionId] = {
        points: answer.awardedPoints,
        comment: answer.teacherComment,
      };
    }
    this.busy.set(false);
  }

  private reload(examId: string): void {
    this.api.results(examId).subscribe((r) => this.results.set(r));
  }
}
