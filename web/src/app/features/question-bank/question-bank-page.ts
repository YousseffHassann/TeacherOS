import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { QuestionBankApi, SubjectsApi, mediaUrl } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import {
  ApiProblem,
  BankQuestionType,
  PagedResult,
  QuestionDetail,
  QuestionDifficulty,
  QuestionReviewStatus,
  QuestionSummary,
  Subject,
} from '../../core/models';

const QUESTION_TYPES: BankQuestionType[] = [
  'Mcq', 'TrueFalse', 'FillBlank', 'ShortAnswer', 'Essay', 'Matching', 'Ordering', 'Programming', 'Mathematical',
];
const DIFFICULTIES: QuestionDifficulty[] = ['Easy', 'Medium', 'Hard'];
const REVIEW_STATUSES: QuestionReviewStatus[] = ['PendingReview', 'Approved', 'Rejected'];

@Component({
  selector: 'app-question-bank-page',
  imports: [ResponsiveTable, FormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'qbank.title' | t }}</h1>
      <span class="head-actions">
        <a class="btn btn-outline" routerLink="/question-bank/generate">{{ 'qbank.gen.title' | t }}</a>
        <a class="btn btn-outline" routerLink="/question-bank/upload">{{ 'qbank.uploadTitle' | t }}</a>
        <a class="btn" routerLink="/question-bank/new">{{ 'qbank.addManual' | t }}</a>
      </span>
    </div>

    <div class="card filters">
      <input class="search" type="search"
             [placeholder]="(semantic() ? 'qbank.semanticPlaceholder' : 'qbank.searchPlaceholder') | t"
             [(ngModel)]="search" (keyup.enter)="reset()" />
      <label class="toggle">
        <input type="checkbox" [ngModel]="semantic()" (ngModelChange)="toggleSemantic($event)" />
        {{ 'qbank.semantic' | t }}
      </label>
      <select [(ngModel)]="subjectId" (ngModelChange)="reset()">
        <option value="">{{ 'qbank.allSubjects' | t }}</option>
        @for (s of subjects(); track s.id) { <option [value]="s.id">{{ s.name }}</option> }
      </select>
      <select [(ngModel)]="reviewStatus" (ngModelChange)="reset()">
        <option value="">{{ 'qbank.allStatuses' | t }}</option>
        @for (rs of reviewStatuses; track rs) { <option [value]="rs">{{ 'qbank.rstatus.' + rs | t }}</option> }
      </select>
      <select [(ngModel)]="questionType" (ngModelChange)="reset()">
        <option value="">{{ 'qbank.allTypes' | t }}</option>
        @for (qt of questionTypes; track qt) { <option [value]="qt">{{ 'qbank.qtype.' + qt | t }}</option> }
      </select>
      <select [(ngModel)]="difficulty" (ngModelChange)="reset()">
        <option value="">{{ 'qbank.allDifficulties' | t }}</option>
        @for (d of difficulties; track d) { <option [value]="d">{{ 'qbank.diff.' + d | t }}</option> }
      </select>
    </div>

    <div class="card">
      @if (result(); as r) {
        @if (r.items.length === 0) {
          <p class="muted">{{ 'qbank.empty' | t }}</p>
        } @else {
          <table appResponsiveTable class="table">
            <thead>
              <tr>
                <th>{{ 'qbank.question' | t }}</th>
                <th>{{ 'qbank.type' | t }}</th>
                <th>{{ 'qbank.difficulty' | t }}</th>
                <th>{{ 'qbank.marks' | t }}</th>
                <th>{{ 'qbank.statusCol' | t }}</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              @for (q of r.items; track q.id) {
                <tr class="row" (click)="toggle(q.id)">
                  <td>
                    {{ q.questionText }}
                    @if (q.imageCount > 0) { <span class="img-badge">🖼️ {{ q.imageCount }}</span> }
                    @if (q.tags.length) {
                      <div class="tags">@for (t of q.tags; track t) { <span class="tag">{{ t }}</span> }</div>
                    }
                  </td>
                  <td>{{ 'qbank.qtype.' + q.questionType | t }}</td>
                  <td>{{ 'qbank.diff.' + q.difficulty | t }}</td>
                  <td>{{ q.marks }}</td>
                  <td><span class="status" [class]="'rs-' + q.reviewStatus">{{ 'qbank.rstatus.' + q.reviewStatus | t }}</span></td>
                  <td class="actions" (click)="$event.stopPropagation()">
                    @if (q.reviewStatus !== 'Approved') {
                      <button class="btn btn-small" (click)="review(q, true)">{{ 'qbank.approve' | t }}</button>
                    }
                    @if (q.reviewStatus !== 'Rejected') {
                      <button class="btn btn-outline btn-small" (click)="review(q, false)">{{ 'qbank.reject' | t }}</button>
                    }
                  </td>
                </tr>
                @if (expanded() === q.id && detail(); as d) {
                  <tr class="detail-row">
                    <td colspan="6">
                      @if (detailError()) { <div class="alert alert-danger">{{ detailError() }}</div> }
                      <div class="q-images">
                        @for (img of d.images; track img.id) {
                          <div class="q-image-item">
                            <img class="q-img" [src]="mediaUrl(img.url)" [alt]="img.caption ?? ''" />
                            <button class="btn btn-outline btn-small danger remove-img" type="button"
                                    [attr.aria-label]="'qbank.form.removeImage' | t"
                                    (click)="deleteImage(d, img.id)">×</button>
                          </div>
                        }
                        @if (d.images.length < 4) {
                          <label class="btn btn-outline btn-small file-btn">
                            {{ 'qbank.form.addImage' | t }}
                            <input type="file" hidden accept=".png,.jpg,.jpeg,.webp,.gif"
                                   (change)="attachImage(d, $event)" />
                          </label>
                        }
                      </div>
                      @if (d.choices.length) {
                        <ul class="choices">
                          @for (c of d.choices; track c.id) {
                            <li [class.correct]="c.isCorrect">
                              {{ c.choiceText }}
                              @if (d.questionType === 'Mcq' && !c.isCorrect) {
                                <button class="btn btn-outline btn-small" type="button"
                                        (click)="setAnswer(d, { choiceIds: [c.id] })">{{ 'qbank.markCorrect' | t }}</button>
                              }
                            </li>
                          }
                        </ul>
                      }
                      @if (needsAnswer(d)) { <p class="no-answer">{{ 'qbank.noAnswer' | t }}</p> }
                      @if (d.questionType === 'TrueFalse') {
                        <p class="answer">
                          {{ 'qbank.answer' | t }}:
                          @for (v of ['true', 'false']; track v) {
                            <button class="btn btn-small" type="button" [class.btn-outline]="d.correctAnswer !== v"
                                    [attr.aria-pressed]="d.correctAnswer === v"
                                    (click)="setAnswer(d, { correctAnswer: v })">
                              {{ (v === 'true' ? 'qbank.form.tfTrue' : 'qbank.form.tfFalse') | t }}
                            </button>
                          }
                        </p>
                      } @else if (d.questionType !== 'Mcq') {
                        <p class="answer">
                          <label [attr.for]="'answer-' + d.id">{{ 'qbank.answer' | t }}:</label>
                          <input #answer type="text" maxlength="2000" [id]="'answer-' + d.id" [value]="d.correctAnswer ?? ''" />
                          <button class="btn btn-outline btn-small" type="button"
                                  (click)="setAnswer(d, { correctAnswer: answer.value })">{{ 'qbank.saveAnswer' | t }}</button>
                        </p>
                      }
                      @if (d.explanation) { <p class="muted">{{ 'qbank.explanation' | t }}: {{ d.explanation }}</p> }
                      <p class="muted meta">
                        {{ d.subjectName }}@if (d.topicName) { · {{ d.topicName }} }
                        @if (d.bloomLevel) { · {{ 'qbank.bloom.' + d.bloomLevel | t }} }
                      </p>
                    </td>
                  </tr>
                }
              }
            </tbody>
          </table>

          <div class="pager">
            <button class="btn btn-outline btn-small" [disabled]="page() <= 1" (click)="go(page() - 1)">‹</button>
            <span class="muted">{{ page() }} / {{ totalPages(r) }}</span>
            <button class="btn btn-outline btn-small" [disabled]="page() >= totalPages(r)" (click)="go(page() + 1)">›</button>
            <span class="muted count">{{ r.totalCount }} {{ 'qbank.total' | t }}</span>
          </div>
        }
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .head-actions { display: inline-flex; gap: 0.5rem; }
    .filters { display: flex; flex-wrap: wrap; gap: 0.5rem; align-items: center; }
    .filters .search { flex: 1; min-width: 200px; }
    .toggle { display: inline-flex; align-items: center; gap: 0.35rem; white-space: nowrap; font-size: 0.85rem; }
    .row { cursor: pointer; }
    .actions { white-space: nowrap; }
    .btn-small { padding: 0.25rem 0.6rem; font-size: 0.8rem; }
    .tags { margin-top: 0.3rem; display: flex; flex-wrap: wrap; gap: 0.25rem; }
    .tag { font-size: 0.72rem; padding: 0.1rem 0.45rem; border-radius: 999px; background: color-mix(in srgb, var(--accent, #06c) 15%, transparent); }
    .status { padding: 0.15rem 0.5rem; border-radius: 999px; font-size: 0.78rem; font-weight: 600; }
    .rs-PendingReview { background: color-mix(in srgb, #d97706 22%, transparent); }
    .rs-Approved { background: color-mix(in srgb, #16a34a 20%, transparent); }
    .rs-Rejected { background: color-mix(in srgb, #dc2626 20%, transparent); }
    .detail-row td { background: var(--surface-2, rgba(0,0,0,0.03)); }
    .img-badge { font-size: 0.75rem; white-space: nowrap; margin-inline-start: 0.35rem; }
    .q-images { display: flex; flex-wrap: wrap; align-items: flex-start; gap: 0.5rem; margin: 0.3rem 0; }
    .q-image-item { position: relative; }
    .q-img { display: block; max-height: 220px; max-width: 100%; object-fit: contain;
             border: 1px solid var(--line); border-radius: 8px; }
    .q-image-item .remove-img { position: absolute; inset-block-start: 0.25rem; inset-inline-end: 0.25rem;
                                background: var(--card, #fff); }
    .file-btn { align-self: center; }
    .choices { margin: 0.3rem 0; padding-inline-start: 1.2rem; }
    .choices li.correct { font-weight: 700; }
    .choices li.correct::after { content: ' ✓'; color: #16a34a; }
    .choices li { margin-block: 0.25rem; }
    .answer { display: flex; flex-wrap: wrap; align-items: center; gap: 0.4rem; }
    .answer input { flex: 1; min-width: 180px; max-width: 480px; }
    .no-answer { color: #b45309; font-weight: 600; }
    .meta { margin-top: 0.3rem; font-size: 0.82rem; }
    .pager { display: flex; align-items: center; gap: 0.6rem; margin-top: 0.75rem; }
    .pager .count { margin-inline-start: auto; }
  `,
})
export class QuestionBankPage implements OnInit {
  private readonly api = inject(QuestionBankApi);
  private readonly subjectsApi = inject(SubjectsApi);

  protected readonly questionTypes = QUESTION_TYPES;
  protected readonly difficulties = DIFFICULTIES;
  protected readonly reviewStatuses = REVIEW_STATUSES;

  protected readonly subjects = signal<Subject[]>([]);
  protected readonly result = signal<PagedResult<QuestionSummary> | null>(null);
  protected readonly page = signal(1);
  protected readonly semantic = signal(false);
  protected readonly expanded = signal<string | null>(null);
  protected readonly detail = signal<QuestionDetail | null>(null);
  protected readonly detailError = signal<string | null>(null);
  protected readonly mediaUrl = mediaUrl;

  protected search = '';
  protected subjectId = '';
  protected reviewStatus: QuestionReviewStatus | '' = '';
  protected questionType: BankQuestionType | '' = '';
  protected difficulty: QuestionDifficulty | '' = '';

  ngOnInit(): void {
    this.subjectsApi.list().subscribe((s) => this.subjects.set(s));
    this.load();
  }

  protected reset(): void {
    this.page.set(1);
    this.load();
  }

  protected toggleSemantic(on: boolean): void {
    this.semantic.set(on);
    this.reset();
  }

  protected go(page: number): void {
    this.page.set(page);
    this.expanded.set(null);
    this.load();
  }

  private load(): void {
    // Semantic mode ranks by meaning and only takes a query + subject; the other filters are
    // structural and don't apply. With no query, fall back to normal filtered search.
    if (this.semantic() && this.search.trim()) {
      this.api.semanticSearch(this.search.trim(), this.subjectId || null, 20).subscribe((r) => this.result.set(r));
      return;
    }
    this.api
      .search({
        page: this.page(),
        pageSize: 20,
        subjectId: this.subjectId || null,
        reviewStatus: this.reviewStatus || null,
        questionType: this.questionType || null,
        difficulty: this.difficulty || null,
        search: this.search.trim() || null,
      })
      .subscribe((r) => this.result.set(r));
  }

  protected toggle(id: string): void {
    if (this.expanded() === id) {
      this.expanded.set(null);
      return;
    }
    this.expanded.set(id);
    this.detail.set(null);
    this.detailError.set(null);
    this.api.get(id).subscribe((d) => this.detail.set(d));
  }

  protected attachImage(detail: QuestionDetail, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    this.detailError.set(null);
    this.api.uploadImage(detail.id, file, null).subscribe({
      next: () => this.refreshDetail(detail.id),
      error: (response: HttpErrorResponse) => this.setDetailError(response),
    });
  }

  protected deleteImage(detail: QuestionDetail, imageId: string): void {
    this.detailError.set(null);
    this.api.deleteImage(detail.id, imageId).subscribe({
      next: () => this.refreshDetail(detail.id),
      error: (response: HttpErrorResponse) => this.setDetailError(response),
    });
  }

  /** Re-fetch the expanded detail and the list, so the row's image badge stays honest. */
  private refreshDetail(id: string): void {
    this.api.get(id).subscribe((d) => {
      if (this.expanded() === id) this.detail.set(d);
    });
    this.load();
  }

  private setDetailError(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    this.detailError.set(problem?.detail ?? problem?.title ?? 'Request failed.');
  }

  /** Auto-graded types need an answer; without one an exam falls back to manual grading. */
  protected needsAnswer(detail: QuestionDetail): boolean {
    if (detail.questionType === 'Mcq') return !detail.choices.some((c) => c.isCorrect);
    return ['TrueFalse', 'FillBlank', 'ShortAnswer', 'Mathematical'].includes(detail.questionType) && !detail.correctAnswer;
  }

  protected setAnswer(detail: QuestionDetail, answer: { choiceIds?: string[]; correctAnswer?: string }): void {
    this.detailError.set(null);
    this.api.setAnswer(detail.id, answer).subscribe({
      next: (d) => {
        if (this.expanded() === d.id) this.detail.set(d);
      },
      error: (response: HttpErrorResponse) => this.setDetailError(response),
    });
  }

  protected review(question: QuestionSummary, approve: boolean): void {
    this.api.review(question.id, approve).subscribe(() => this.load());
  }

  protected totalPages(result: PagedResult<QuestionSummary>): number {
    return Math.max(1, Math.ceil(result.totalCount / result.pageSize));
  }
}
