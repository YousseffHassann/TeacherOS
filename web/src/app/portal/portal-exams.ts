import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnDestroy, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe, DecimalPipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { ExamsApi, StudentPortalApi, mediaUrl } from '../core/api.services';
import { DialogService } from '../core/dialog';
import { ForecastApi, MyExamForecast } from '../core/forecast';
import { I18n, TPipe } from '../core/i18n';
import {
  AnswerPhoto, ApiProblem, Attempt, AttemptResult, AttemptReview, MyExam, QuestionType, SubmitAnswer, TakeOption,
  TakeQuestion,
} from '../core/models';
import { AnswerPhotos } from '../features/science/answer-photos';
import { MathText } from '../features/science/math-text';
import { OrderList } from '../features/science/order-list';
import { BoardPin, PinBoard } from '../features/science/pin-board';
import { ScienceInput } from '../features/science/science-input';
import { SketchPad } from '../features/science/sketch-pad';
import { SketchScene, emptyScene } from '../features/science/sketch-model';
import { StructuredAnswer, isStructured } from '../features/science/structured-answer';

/** The written kinds, which can also be answered on paper and photographed (mirrors the backend). */
const PHOTO_ANSWER_TYPES: QuestionType[] = ['ShortAnswer', 'Essay', 'Drawing'];
const MAX_ANSWER_PHOTOS = 4; // mirrors AnswerPhotoStore.MaxPerExamAnswer
const NO_PHOTOS: AnswerPhoto[] = [];

@Component({
  selector: 'app-portal-exams',
  imports: [DatePipe, DecimalPipe, RouterLink, TPipe],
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
            @if (exam.myStatus === 'NotStarted' && forecasts()[exam.id]; as fc) {
              <p class="forecast {{ fc.outlook }}">
                🔮 {{ 'forecast.yours' | t }} ~{{ fc.predictedPercent | number: '1.0-0' }}% · {{ 'forecast.student.' + fc.outlook | t }}
                @if (fc.review.length) {
                  <br /><span class="muted">{{ 'forecast.reviewFirst' | t }}: {{ reviewNames(fc) }}</span>
                  · <a routerLink="/portal/rematch">{{ 'forecast.practise' | t }}</a>
                }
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
              @case ('TimedOut') {
                <span class="badge badge-warn">{{ 'sportal.status.TimedOut' | t }}</span>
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
              }
            }
            <!-- A failed lesson quiz, or a retake the teacher granted while extending the exam
                 (which can come before the last attempt is even graded). -->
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
            } @else if (exam.reviewOpensAtUtc) {
              <span class="muted small">🔒 {{ 'sportal.reviewOpensAt' | t }} {{ exam.reviewOpensAtUtc | date: 'medium' }}</span>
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
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .exam { margin-top: 0.8rem; display: flex; justify-content: space-between; align-items: center; gap: 1rem; flex-wrap: wrap; }
    .exam h3 { margin: 0; }
    .small { font-size: 0.85rem; margin: 0.2rem 0 0; }
    .e-side { display: flex; align-items: center; gap: 0.7rem; }
    .score { font-weight: 750; color: var(--brand); font-size: 1.1rem; }
    .forecast { margin: 0.45rem 0 0; font-size: 0.88rem; padding: 0.4rem 0.65rem; border-radius: 8px; background: var(--raised); }
    .forecast.OnTrack { background: var(--ok-bg); }
    .forecast.Borderline { background: var(--warn-bg); }
    .forecast.AtRisk { background: var(--danger-bg); }
  `,
})
export class PortalExamsPage {
  private readonly api = inject(StudentPortalApi);
  private readonly forecastApi = inject(ForecastApi);
  protected readonly exams = signal<MyExam[] | null>(null);
  /** Forecasts for the exams still ahead, by exam id. */
  protected readonly forecasts = signal<Record<string, MyExamForecast>>({});

  constructor() {
    this.api.exams().subscribe((list) => this.exams.set(list));
    this.forecastApi.mine().subscribe({
      next: (list) => this.forecasts.set(Object.fromEntries(list.map((f) => [f.examId, f]))),
      error: () => this.forecasts.set({}),
    });
  }

  protected reviewNames(forecast: MyExamForecast): string {
    return forecast.review.map((r) => r.topicName).join(', ');
  }
}

@Component({
  selector: 'app-portal-exam-review',
  imports: [RouterLink, TPipe, MathText, StructuredAnswer, AnswerPhotos],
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
            <strong>{{ qi + 1 }}. <app-math-text [text]="answer.questionText" /></strong>
            @if (answer.unanswered) {
              <span class="badge badge-warn">{{ 'sportal.notAnswered' | t }}</span>
            } @else if (answer.isCorrect === true) {
              <span class="badge badge-ok">{{ 'exams.correct' | t }}</span>
            } @else if (answer.isCorrect === false) {
              <span class="badge badge-danger">{{ 'sportal.incorrect' | t }}</span>
            }
          </div>
          <!-- A Labeling answer shows its first figure itself, with the pins marked on it. -->
          @if (answer.images.length > (answer.questionType === 'Labeling' ? 1 : 0)) {
            <div class="q-images">
              @for (img of answer.images; track img.id; let first = $first) {
                @if (!(first && answer.questionType === 'Labeling')) {
                  <img class="q-image" [src]="mediaUrl(img.url)" [alt]="img.caption ?? ''" draggable="false" />
                }
              }
            </div>
          }
          @if (isStructured(answer.questionType)) {
            <p class="muted">{{ 'sportal.yourAnswer' | t }} ({{ answer.awardedPoints ?? '—' }} / {{ answer.points }}):</p>
            <app-structured-answer [answer]="answer" />
          } @else {
            <p><span class="muted">{{ 'sportal.yourAnswer' | t }}:</span>
              <app-math-text [text]="answer.selectedOptionText ?? answer.answerText ?? (answer.answerPhotos?.length ? '' : '—')" /></p>
          }
          @if (answer.answerPhotos?.length) {
            <app-answer-photos class="answer-photos" [photos]="answer.answerPhotos!" />
          }
          @if (!isStructured(answer.questionType) && answer.correctAnswer) {
            <p><span class="muted">{{ (answer.questionType === 'Essay' ? 'sportal.modelAnswer' : 'exams.correctAnswer') | t }}:</span>
              <app-math-text [text]="answer.correctAnswer" /></p>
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
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .score-line { margin-top: -0.5rem; }
    .review-answer { margin-bottom: 0.8rem; border-inline-start: 4px solid var(--line); }
    .review-answer.correct { border-inline-start-color: var(--ok); }
    .review-answer.incorrect { border-inline-start-color: var(--danger); }
    .answer-head { display: flex; align-items: center; justify-content: space-between; gap: 0.8rem; flex-wrap: wrap; }
    .review-answer p { margin: 0.55rem 0 0; white-space: pre-wrap; }
    .answer-photos { margin-top: 0.55rem; }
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
  protected readonly isStructured = isStructured;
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
  imports: [FormsModule, RouterLink, TPipe, MathText, ScienceInput, OrderList, PinBoard, SketchPad, AnswerPhotos],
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
            <strong>{{ qi + 1 }}. <app-math-text [text]="question.questionText" /></strong>
            <span class="muted">({{ question.points }})</span>
          </div>

          <!-- A Labeling question's first figure is its pin board, further down. -->
          @if (question.images.length > (question.questionType === 'Labeling' ? 1 : 0)) {
            <div class="q-images">
              @for (img of question.images; track img.id; let first = $first) {
                @if (!(first && question.questionType === 'Labeling')) {
                  <img class="q-image" [src]="mediaUrl(img.url)" [alt]="img.caption ?? ''" draggable="false" />
                }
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
                  <app-math-text [text]="option.optionText" />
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
              <app-science-input [value]="answers[question.id]?.answerText ?? ''" [maxlength]="8000"
                                 (valueChange)="answers[question.id] = { answerText: $event, selectedOptionId: null }" />
            }
            @case ('Essay') {
              <app-science-input [multiline]="true" [rows]="5" [maxlength]="8000"
                                 [value]="answers[question.id]?.answerText ?? ''"
                                 (valueChange)="answers[question.id] = { answerText: $event, selectedOptionId: null }" />
            }
            @case ('Ordering') {
              <p class="muted small">{{ 'sportal.orderingHint' | t }}</p>
              <app-order-list [items]="orderOf(question)" (reordered)="orders[question.id] = $event" />
            }
            @case ('Labeling') {
              <p class="muted small">{{ (question.typedLabels ? 'sportal.labelingTypedHint' : 'sportal.labelingHint') | t }}</p>
              @if (question.images[0]; as board) {
                <app-pin-board [imageUrl]="mediaUrl(board.url)" [pins]="boardPins(question)"
                               (pinSelected)="focusPin(question, $event)" />
              }
              <div class="pin-rows">
                @for (pin of question.pins ?? []; track pin.id) {
                  <label class="pin-row" [class.active]="activePin[question.id] === pin.id">
                    <span class="pin-no">{{ pin.number }}</span>
                    @if (question.typedLabels) {
                      <input class="text-answer" [id]="'pin-' + pin.id" dir="auto" maxlength="200"
                             [ngModel]="labelOf(question, pin.id)" (ngModelChange)="setLabel(question, pin.id, $event)"
                             (focus)="activePin[question.id] = pin.id" />
                    } @else {
                      <select class="text-answer" [id]="'pin-' + pin.id" [ngModel]="labelOf(question, pin.id)"
                              (ngModelChange)="setLabel(question, pin.id, $event)" (focus)="activePin[question.id] = pin.id">
                        <option value="">{{ 'sportal.choosePinName' | t }}</option>
                        @for (name of question.wordBank ?? []; track name) { <option [value]="name">{{ name }}</option> }
                      </select>
                    }
                  </label>
                }
              </div>
            }
            @case ('Drawing') {
              <p class="muted small">{{ 'sportal.drawingHint' | t }}</p>
              <app-sketch-pad [scene]="sketchOf(question)" (sceneChange)="sketches[question.id] = $event"
                              [imageUrl]="question.images[0] ? mediaUrl(question.images[0].url) : null" />
            }
          }

          @if (takesPhotos(question)) {
            <p class="muted small">
              {{ (question.questionType === 'Drawing' ? 'sportal.photoDrawingHint' : 'sportal.photoAnswerHint') | t }}
            </p>
            <app-answer-photos [editable]="true" [max]="maxPhotos" [allowDrawing]="question.questionType !== 'Drawing'"
                               [photos]="photosOf(question)" (photosChange)="photos[question.id] = $event"
                               [uploader]="uploaderFor(question)" [remover]="removePhoto"
                               (busyChange)="uploads.set(uploads() + ($event ? 1 : -1))" />
          }
        </div>
      }

      <div class="submit-row">
        <!-- Held while a photo is still going up, so submitting never leaves it behind. -->
        <button class="btn" [disabled]="busy() || uploads() > 0" (click)="submit()">{{ 'sportal.submitExam' | t }}</button>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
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
    .text-answer { border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.75rem; width: 100%; font-family: inherit;
                   background: var(--card); color: var(--ink); }
    .small { font-size: 0.85rem; margin: 0; }
    .pin-rows { display: grid; gap: 0.4rem; grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr)); }
    .pin-row { display: flex; align-items: center; gap: 0.5rem; padding: 0.25rem; border-radius: 10px; border: 2px solid transparent; }
    .pin-row.active { border-color: var(--brand-ring); }
    .pin-no { flex: none; width: 1.7rem; height: 1.7rem; border-radius: 50%; background: var(--brand); color: var(--on-brand);
              display: grid; place-items: center; font-size: 0.8rem; font-weight: 700; }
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
  /** Ordering: the student's sequence per question — absent until they arrange (or confirm) it. */
  protected orders: Record<string, TakeOption[]> = {};
  /** Labeling: pin id → chosen / typed name, per question; and the pin being answered. */
  protected labels: Record<string, Record<string, string>> = {};
  protected activePin: Record<string, string> = {};
  /** Drawing: the sketch per question. */
  protected sketches: Record<string, SketchScene> = {};
  private readonly blankSketches: Record<string, SketchScene> = {};
  /** Photos attached to written answers, per question. Unlike the rest they are already on the
   *  server (uploaded as they are picked), so they are not part of the submit payload. */
  protected photos: Record<string, AnswerPhoto[]> = {};
  protected readonly maxPhotos = MAX_ANSWER_PHOTOS;
  /** Photo uploads / removals still in flight. */
  protected readonly uploads = signal(0);
  private readonly uploaders: Record<string, (file: File) => Observable<AnswerPhoto>> = {};
  protected readonly removePhoto = (photo: AnswerPhoto) => this.api.removeAnswerPhoto(this.id(), photo.id);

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

    const payload = this.buildPayload();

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

  protected orderOf(question: TakeQuestion): TakeOption[] {
    return this.orders[question.id] ?? question.options;
  }

  protected labelOf(question: TakeQuestion, pinId: string): string {
    return this.labels[question.id]?.[pinId] ?? '';
  }

  protected setLabel(question: TakeQuestion, pinId: string, name: string): void {
    this.labels[question.id] = { ...this.labels[question.id], [pinId]: name };
  }

  protected boardPins(question: TakeQuestion): BoardPin[] {
    return (question.pins ?? []).map((pin) => ({
      number: pin.number,
      x: pin.x,
      y: pin.y,
      state: this.activePin[question.id] === pin.id ? 'active' : this.labelOf(question, pin.id).trim() ? 'filled' : 'idle',
    }));
  }

  /** Tapping a pin on the map jumps to its answer field. */
  protected focusPin(question: TakeQuestion, index: number): void {
    const pin = question.pins?.[index];
    if (!pin) return;
    this.activePin[question.id] = pin.id;
    document.getElementById('pin-' + pin.id)?.focus();
  }

  protected takesPhotos(question: TakeQuestion): boolean {
    return PHOTO_ANSWER_TYPES.includes(question.questionType);
  }

  /** What is attached now: this session's list, else what the attempt came back with on (re)load. */
  protected photosOf(question: TakeQuestion): AnswerPhoto[] {
    return this.photos[question.id] ?? question.answerPhotos ?? NO_PHOTOS;
  }

  /** One stable upload function per question (it is an input of the photo strip). */
  protected uploaderFor(question: TakeQuestion): (file: File) => Observable<AnswerPhoto> {
    return (this.uploaders[question.id] ??= (file) => this.api.uploadAnswerPhoto(this.id(), question.id, file));
  }

  /** One stable blank scene per question, so an untouched pad is not re-created every render. */
  protected sketchOf(question: TakeQuestion): SketchScene {
    return this.sketches[question.id] ?? (this.blankSketches[question.id] ??= emptyScene());
  }

  /** Only what the student actually answered is sent — an untouched question stays unanswered. */
  private buildPayload(): SubmitAnswer[] {
    const payload: SubmitAnswer[] = Object.entries(this.answers).map(([questionId, answer]) => ({
      questionId,
      answerText: answer.answerText,
      selectedOptionId: answer.selectedOptionId,
    }));
    const structured = (questionId: string): SubmitAnswer => ({ questionId, answerText: null, selectedOptionId: null });
    for (const [questionId, order] of Object.entries(this.orders))
      payload.push({ ...structured(questionId), orderedOptionIds: order.map((item) => item.id) });
    for (const [questionId, names] of Object.entries(this.labels)) {
      const pinLabels = Object.fromEntries(Object.entries(names).filter(([, name]) => name.trim()));
      if (Object.keys(pinLabels).length) payload.push({ ...structured(questionId), pinLabels });
    }
    for (const [questionId, scene] of Object.entries(this.sketches))
      if (scene.shapes.length) payload.push({ ...structured(questionId), sketch: JSON.stringify(scene) });
    return payload;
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
