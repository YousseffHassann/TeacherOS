import { Component, effect, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ExamsApi, mediaUrl } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { AnswerReview, AttemptReview, ExamResults } from '../../core/models';

/** Results analytics + manual grading of subjective answers. */
@Component({
  selector: 'app-exam-results',
  imports: [RouterLink, DatePipe, FormsModule, TPipe],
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

      <div class="card section">
        <h3>{{ 'exams.attempts' | t }}</h3>
        <table class="table">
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
                <td>
                  <span class="badge"
                        [class.badge-ok]="attempt.status === 'Graded'"
                        [class.badge-warn]="attempt.status === 'Submitted'"
                        [class.badge-off]="attempt.status === 'InProgress'">
                    {{ 'attempt.' + attempt.status | t }}
                  </span>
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
          <h3>{{ 'exams.reviewTitle' | t }} — {{ i18n.name(a.summary.studentName, a.summary.studentNameAr) }}
            <span class="muted">({{ a.summary.totalScore ?? 0 }} / {{ r.maxScore }})</span>
          </h3>
          @for (answer of a.answers; track answer.questionId) {
            <div class="answer" [class.pending]="answer.awardedPoints === null">
              <div class="answer-head">
                <strong>{{ answer.questionText }}</strong>
                <span class="muted">({{ answer.awardedPoints ?? '—' }} / {{ answer.points }})</span>
                @if (answer.isCorrect === true) { <span class="badge badge-ok">✓</span> }
                @else if (answer.isCorrect === false) { <span class="badge badge-danger">✗</span> }
                @else { <span class="badge badge-warn">{{ 'exams.pending' | t }}</span> }
              </div>
              @if (answer.images.length) {
                <div class="q-images">
                  @for (img of answer.images; track img.id) {
                    <img class="q-image" [src]="mediaUrl(img.url)" [alt]="img.caption ?? ''" />
                  }
                </div>
              }
              <p class="student-answer">{{ answer.selectedOptionText ?? answer.answerText ?? '—' }}</p>
              @if (answer.correctAnswer && answer.isCorrect === false) {
                <p class="muted small">{{ 'exams.correctAnswer' | t }}: {{ answer.correctAnswer }}</p>
              }
              @if (answer.questionType === 'Essay' || answer.questionType === 'ShortAnswer') {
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
                    {{ 'exams.saveScore' | t }}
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
  styles: `
    .head-actions { display: flex; gap: 0.5rem; }
    .stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 1rem; margin-bottom: 1rem; }
    .stat-value { font-size: 1.8rem; font-weight: 750; }
    .section { margin-bottom: 1rem; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .answer { border: 1px solid var(--line); border-radius: 8px; padding: 0.8rem 1rem; margin-top: 0.7rem; }
    .answer.pending { border-color: var(--warn); background: var(--warn-bg); }
    .answer-head { display: flex; gap: 0.6rem; align-items: center; flex-wrap: wrap; }
    .q-images { display: flex; flex-wrap: wrap; gap: 0.5rem; margin-top: 0.4rem; }
    .q-image { display: block; max-height: 220px; max-width: 100%; object-fit: contain;
               border: 1px solid var(--line); border-radius: 8px; }
    .student-answer { margin: 0.4rem 0; white-space: pre-wrap; }
    .small { font-size: 0.82rem; }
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

  protected readonly results = signal<ExamResults | null>(null);
  protected readonly attempt = signal<AttemptReview | null>(null);
  protected readonly busy = signal(false);
  protected drafts: Record<string, { points: number | null; comment: string | null }> = {};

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
