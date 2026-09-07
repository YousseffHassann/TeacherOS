import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { concatMap, from, map } from 'rxjs';
import { CoursesApi, ExamsApi, GroupsApi, LessonsApi, mediaUrl } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import {
  ApiProblem,
  AssessmentStatus,
  Course,
  Exam,
  Group,
  LessonListItem,
  QuestionImageInfo,
  QuestionType,
} from '../../core/models';

interface OptionDraft {
  optionText: string;
  isCorrect: boolean;
}

/** A figure picked in the builder but not uploaded yet (uploads run after the exam is saved). */
interface PendingImage {
  file: File;
  preview: string;
}

interface QuestionDraft {
  /** Saved question id (null for one added in this session). Frozen exams edit essay model
   *  answers per question through it. */
  id: string | null;
  questionType: QuestionType;
  questionText: string;
  points: number;
  /** TrueFalse: "true"/"false". ShortAnswer: expected answer. Essay: model answer (AI marking guide). */
  correctAnswer: string | null;
  explanation: string | null;
  options: OptionDraft[];
  /** Figures already saved on the exam question; removing one just drops the reference. */
  images: QuestionImageInfo[];
  /** Figures picked here, uploaded question-by-question once the exam is saved. */
  pendingImages: PendingImage[];
}

const MAX_IMAGES = 4;
const MAX_IMAGE_BYTES = 5 * 1024 * 1024; // mirrors the backend's per-image cap

/** Exam builder: template-driven drafts keep the dynamic question list simple. */
@Component({
  selector: 'app-exam-form',
  imports: [FormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ (id() ? 'exams.edit' : 'exams.new') | t }}</h1>
      <a class="btn btn-outline" routerLink="/exams">{{ 'common.back' | t }}</a>
    </div>

    <div class="card form-card">
      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }
      @if (frozen()) {
        <div class="alert alert-warn">{{ 'exams.frozen' | t }}</div>
      }

      @if (!id()) {
        <div class="field">
          <label for="courseId">{{ 'groups.course' | t }}</label>
          <select id="courseId" [(ngModel)]="courseId" (ngModelChange)="onCourseChange()">
            <option value="" disabled>{{ 'groups.selectCourse' | t }}</option>
            @for (course of courses(); track course.id) {
              <option [value]="course.id">{{ course.title }}</option>
            }
          </select>
        </div>
      }

      <div class="field">
        <label for="groupId">{{ 'lessons.group' | t }}</label>
        <select id="groupId" [(ngModel)]="groupId">
          <option [ngValue]="null">{{ 'lessons.wholeCourse' | t }}</option>
          @for (group of courseGroups(); track group.id) {
            <option [ngValue]="group.id">{{ group.name }}</option>
          }
        </select>
      </div>

      <div class="grid">
        <div class="field">
          <label for="lessonId">{{ 'exams.linkedLesson' | t }}</label>
          <select id="lessonId" [(ngModel)]="lessonId">
            <option [ngValue]="null">{{ 'exams.notLinked' | t }}</option>
            @for (lesson of courseLessons(); track lesson.id) {
              <option [ngValue]="lesson.id">{{ lesson.title }}</option>
            }
          </select>
        </div>
        @if (lessonId) {
          <div class="field">
            <label for="passPercent">{{ 'exams.passPercent' | t }}</label>
            <input id="passPercent" type="number" min="1" max="100" [(ngModel)]="passPercent" />
          </div>
        }
      </div>
      @if (lessonId) {
        <p class="muted small">{{ 'exams.linkedLessonHint' | t }}</p>
      }

      <div class="grid">
        <div class="field">
          <label for="title">{{ 'courses.titleField' | t }}</label>
          <input id="title" [(ngModel)]="title" />
        </div>
        <div class="field">
          <label for="duration">{{ 'exams.duration' | t }}</label>
          <input id="duration" type="number" min="1" max="600" [(ngModel)]="durationMinutes" />
        </div>
        <div class="field">
          <label for="from">{{ 'exams.availableFrom' | t }}</label>
          <input id="from" type="datetime-local" [(ngModel)]="availableFrom" />
        </div>
        <div class="field">
          <label for="to">{{ 'exams.availableTo' | t }}</label>
          <input id="to" type="datetime-local" [(ngModel)]="availableTo" />
        </div>
        <div class="field">
          <label for="status">{{ 'common.status' | t }}</label>
          <select id="status" [(ngModel)]="status">
            <option value="Draft">{{ 'assess.Draft' | t }}</option>
            <option value="Published">{{ 'assess.Published' | t }}</option>
            <option value="Closed">{{ 'assess.Closed' | t }}</option>
          </select>
        </div>
      </div>

      <div class="field">
        <label for="description">{{ 'courses.description' | t }}</label>
        <textarea id="description" [(ngModel)]="description" rows="2"></textarea>
      </div>
    </div>

    @if (!frozen()) {
      <div class="questions-head">
        <h2>{{ 'exams.questions' | t }} <span class="muted">({{ totalPoints() }} {{ 'exams.points' | t }})</span></h2>
        <button class="btn btn-outline" (click)="addQuestion()">{{ 'exams.addQuestion' | t }}</button>
      </div>

      @for (q of questions(); track $index; let qi = $index) {
        <div class="card question-card">
          <div class="q-head">
            <strong>Q{{ qi + 1 }}</strong>
            <select [(ngModel)]="q.questionType" (ngModelChange)="onTypeChange(q)">
              <option value="Mcq">{{ 'exams.type.Mcq' | t }}</option>
              <option value="TrueFalse">{{ 'exams.type.TrueFalse' | t }}</option>
              <option value="ShortAnswer">{{ 'exams.type.ShortAnswer' | t }}</option>
              <option value="Essay">{{ 'exams.type.Essay' | t }}</option>
            </select>
            <input class="points" type="number" min="0.5" step="0.5" [(ngModel)]="q.points"
                   [attr.aria-label]="'exams.points' | t" />
            <button class="btn btn-outline btn-small danger" (click)="removeQuestion(qi)">
              {{ 'exams.remove' | t }}
            </button>
          </div>

          @if (q.images.length || q.pendingImages.length) {
            <div class="q-images">
              @for (img of q.images; track img.id; let ii = $index) {
                <div class="q-image-item">
                  <img [src]="mediaUrl(img.url)" [alt]="img.caption ?? ''" />
                  <button class="btn btn-outline btn-small danger remove-img" type="button"
                          [attr.aria-label]="'qbank.form.removeImage' | t"
                          (click)="removeImage(q, ii)">×</button>
                </div>
              }
              @for (pending of q.pendingImages; track $index; let pi = $index) {
                <div class="q-image-item pending">
                  <img [src]="pending.preview" alt="" />
                  <button class="btn btn-outline btn-small danger remove-img" type="button"
                          [attr.aria-label]="'qbank.form.removeImage' | t"
                          (click)="removePendingImage(q, pi)">×</button>
                </div>
              }
            </div>
          }

          <textarea rows="2" [(ngModel)]="q.questionText" [placeholder]="'exams.questionText' | t"></textarea>

          @if (q.images.length + q.pendingImages.length < maxImages) {
            <label class="btn btn-outline btn-small add-image">
              🖼️ {{ 'qbank.form.addImage' | t }}
              <input type="file" hidden accept=".png,.jpg,.jpeg,.webp,.gif"
                     (change)="onImagePicked(q, $event)" />
            </label>
          }

          @switch (q.questionType) {
            @case ('Mcq') {
              <div class="options">
                <span class="muted small">{{ 'exams.options' | t }}</span>
                @for (option of q.options; track $index; let oi = $index) {
                  <div class="option-row">
                    <input type="radio" [name]="'correct-' + qi" [checked]="option.isCorrect"
                           (change)="setCorrect(q, oi)" [attr.aria-label]="'exams.correct' | t" />
                    <input class="option-text" [(ngModel)]="option.optionText" />
                    <button class="btn btn-outline btn-small danger" (click)="q.options.splice(oi, 1)">×</button>
                  </div>
                }
                <button class="btn btn-outline btn-small" (click)="q.options.push({ optionText: '', isCorrect: false })">
                  {{ 'exams.addOption' | t }}
                </button>
              </div>
            }
            @case ('TrueFalse') {
              <div class="field inline">
                <label>{{ 'exams.correctAnswer' | t }}</label>
                <select [(ngModel)]="q.correctAnswer">
                  <option value="true">{{ 'exams.correct' | t }} ✓ (True)</option>
                  <option value="false">✗ (False)</option>
                </select>
              </div>
            }
            @case ('ShortAnswer') {
              <div class="field inline">
                <label>{{ 'exams.expectedAnswer' | t }}</label>
                <input [(ngModel)]="q.correctAnswer" />
              </div>
            }
            @case ('Essay') {
              <div class="field">
                <label>{{ 'exams.modelAnswer' | t }}</label>
                <textarea rows="3" [(ngModel)]="q.correctAnswer"
                          [placeholder]="'exams.modelAnswerEmpty' | t" maxlength="4000"></textarea>
                <p class="muted small">{{ 'exams.modelAnswerHint' | t }}</p>
              </div>
            }
          }
        </div>
      }
    } @else if (essayQuestions().length) {
      <div class="questions-head">
        <h2>{{ 'exams.modelAnswers' | t }}</h2>
      </div>
      <p class="muted small model-hint">{{ 'exams.modelAnswersHint' | t }}</p>
      @for (q of essayQuestions(); track q.id) {
        <div class="card question-card">
          <strong>{{ q.questionText }}</strong>
          <textarea rows="3" [(ngModel)]="q.correctAnswer"
                    [placeholder]="'exams.modelAnswerEmpty' | t" maxlength="4000"></textarea>
          <div class="model-actions">
            <span class="muted small">{{ 'exams.modelAnswerHint' | t }}</span>
            <button class="btn btn-outline btn-small" [disabled]="savingModelAnswer() === q.id"
                    (click)="saveModelAnswer(q)">
              {{ (savingModelAnswer() === q.id ? 'common.saving' : 'exams.saveModelAnswer') | t }}
            </button>
          </div>
          @if (modelAnswerSaved() === q.id) {
            <span class="badge badge-ok">{{ 'exams.modelAnswerSaved' | t }}</span>
          }
        </div>
      }
    }

    <div class="save-row">
      <button class="btn" [disabled]="!valid() || saving()" (click)="submit()">
        {{ (saving() ? 'common.saving' : 'exams.save') | t }}
      </button>
    </div>
  `,
  styles: `
    .form-card { max-width: 780px; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(200px, 1fr)); gap: 0 1rem; }
    .field textarea, .field input, .field select { width: 100%; }
    .questions-head { display: flex; justify-content: space-between; align-items: center; margin: 1.2rem 0 0.7rem; max-width: 780px; }
    .question-card { max-width: 780px; margin-bottom: 0.8rem; display: grid; gap: 0.6rem; }
    .q-head { display: flex; gap: 0.6rem; align-items: center; }
    .q-head select { border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; }
    .q-head .points { width: 80px; border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; }
    .q-head .danger { margin-inline-start: auto; }
    textarea { border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; font-family: inherit; }
    .options { display: grid; gap: 0.4rem; }
    .option-row { display: flex; gap: 0.5rem; align-items: center; }
    .option-text { flex: 1; border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .danger { color: var(--danger); border-color: var(--danger); }
    .q-images { display: flex; flex-wrap: wrap; gap: 0.5rem; }
    .q-image-item { position: relative; }
    .q-image-item img { display: block; max-height: 160px; max-width: 240px; object-fit: contain;
                        border: 1px solid var(--line); border-radius: 8px; }
    .q-image-item .remove-img { position: absolute; inset-block-start: 0.25rem; inset-inline-end: 0.25rem;
                                background: var(--card, #fff); }
    .q-image-item.pending img { opacity: 0.75; border-style: dashed; }
    .add-image { justify-self: start; cursor: pointer; }
    .model-hint { max-width: 780px; margin: 0 0 0.6rem; }
    .model-actions { display: flex; justify-content: space-between; align-items: center; gap: 0.8rem; flex-wrap: wrap; }
    .badge { justify-self: start; }
    .inline { margin: 0; }
    .small { font-size: 0.8rem; }
    .save-row { max-width: 780px; display: flex; justify-content: flex-end; margin-top: 0.5rem; }
  `,
})
export class ExamFormPage {
  readonly id = input<string | undefined>();

  private readonly api = inject(ExamsApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly lessonsApi = inject(LessonsApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);

  protected readonly mediaUrl = mediaUrl;
  protected readonly maxImages = MAX_IMAGES;

  /** Set once a create succeeds, so re-submitting (e.g. after a failed image upload)
   *  updates the same exam instead of creating a duplicate. */
  private savedExamId: string | null = null;
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly courses = signal<Course[]>([]);
  protected readonly allGroups = signal<Group[]>([]);
  protected readonly courseLessons = signal<LessonListItem[]>([]);
  protected readonly questions = signal<QuestionDraft[]>([]);
  protected readonly frozen = signal(false);
  /** Frozen exams: id of the essay question whose model answer is being saved / was just saved. */
  protected readonly savingModelAnswer = signal<string | null>(null);
  protected readonly modelAnswerSaved = signal<string | null>(null);

  protected courseId = '';
  protected groupId: string | null = null;
  protected lessonId: string | null = null;
  protected passPercent = 50;
  protected title = '';
  protected description: string | null = null;
  protected durationMinutes = 30;
  protected availableFrom: string | null = null;
  protected availableTo: string | null = null;
  protected status: AssessmentStatus = 'Draft';

  protected readonly essayQuestions = computed(() =>
    this.questions().filter((q) => q.questionType === 'Essay' && q.id),
  );

  protected readonly courseGroups = computed(() =>
    this.allGroups().filter((g) => g.courseId === this.courseId),
  );

  protected totalPoints(): number {
    return this.questions().reduce((sum, q) => sum + (Number(q.points) || 0), 0);
  }

  protected valid(): boolean {
    if (!this.title.trim() || !this.courseId) return false;
    if (this.frozen()) return true;
    return this.questions().every((q) => {
      if (!q.questionText.trim() || q.points <= 0) return false;
      if (q.questionType === 'Mcq')
        return q.options.length >= 2 &&
          q.options.filter((o) => o.isCorrect).length === 1 &&
          q.options.every((o) => o.optionText.trim());
      if (q.questionType === 'TrueFalse') return q.correctAnswer === 'true' || q.correctAnswer === 'false';
      return true;
    });
  }

  constructor() {
    this.coursesApi.list(1, 100).subscribe((r) => this.courses.set(r.items));
    this.groupsApi.list(1, 100).subscribe((r) => this.allGroups.set(r.items));

    effect(() => {
      const examId = this.id();
      if (!examId) return;
      this.api.get(examId).subscribe((exam) => {
        this.courseId = exam.courseId;
        this.groupId = exam.groupId;
        this.lessonId = exam.lessonId;
        this.passPercent = exam.passPercent;
        this.loadLessons();
        this.title = exam.title;
        this.description = exam.description;
        this.durationMinutes = exam.durationMinutes;
        this.availableFrom = exam.availableFromUtc?.slice(0, 16) ?? null;
        this.availableTo = exam.availableToUtc?.slice(0, 16) ?? null;
        this.status = exam.status;
        this.questions.set(exam.questions.map((q) => ({
          id: q.id,
          questionType: q.questionType,
          questionText: q.questionText,
          points: q.points,
          correctAnswer: q.correctAnswer,
          explanation: q.explanation,
          options: q.options.map((o) => ({ optionText: o.optionText, isCorrect: o.isCorrect })),
          images: q.images,
          pendingImages: [],
        })));
      });
      this.api.results(examId).subscribe((r) => this.frozen.set(r.attemptCount > 0));
    });
  }

  onCourseChange(): void {
    this.groupId = null;
    this.lessonId = null;
    this.loadLessons();
  }

  private loadLessons(): void {
    if (!this.courseId) {
      this.courseLessons.set([]);
      return;
    }
    this.lessonsApi.list(1, 100, this.courseId).subscribe((r) => this.courseLessons.set(r.items));
  }

  addQuestion(): void {
    this.questions.update((list) => [
      ...list,
      {
        id: null,
        questionType: 'Mcq',
        questionText: '',
        points: 1,
        correctAnswer: null,
        explanation: null,
        options: [
          { optionText: '', isCorrect: true },
          { optionText: '', isCorrect: false },
        ],
        images: [],
        pendingImages: [],
      },
    ]);
  }

  removeQuestion(index: number): void {
    this.questions.update((list) => list.filter((_, i) => i !== index));
  }

  onTypeChange(question: QuestionDraft): void {
    if (question.questionType === 'Mcq' && question.options.length === 0) {
      question.options = [
        { optionText: '', isCorrect: true },
        { optionText: '', isCorrect: false },
      ];
    }
    if (question.questionType === 'TrueFalse') question.correctAnswer = 'true';
    if (question.questionType === 'Essay') question.correctAnswer = null;
  }

  /** Frozen exams: the model answer is the one question field that stays editable (students
   *  never see it), saved per question through its own endpoint. */
  saveModelAnswer(question: QuestionDraft): void {
    const examId = this.id();
    if (!examId || !question.id) return;
    this.savingModelAnswer.set(question.id);
    this.modelAnswerSaved.set(null);
    this.error.set(null);
    this.api.setModelAnswer(examId, question.id, question.correctAnswer?.trim() || null).subscribe({
      next: (saved) => {
        question.correctAnswer = saved.correctAnswer;
        this.savingModelAnswer.set(null);
        this.modelAnswerSaved.set(question.id);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.savingModelAnswer.set(null);
      },
    });
  }

  setCorrect(question: QuestionDraft, optionIndex: number): void {
    question.options = question.options.map((o, i) => ({ ...o, isCorrect: i === optionIndex }));
  }

  removeImage(question: QuestionDraft, imageIndex: number): void {
    question.images = question.images.filter((_, i) => i !== imageIndex);
  }

  onImagePicked(question: QuestionDraft, event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file || question.images.length + question.pendingImages.length >= MAX_IMAGES) return;
    if (file.size > MAX_IMAGE_BYTES) {
      this.error.set(this.i18n.t('qbank.imageTooLarge'));
      return;
    }
    const reader = new FileReader();
    reader.onload = () => {
      question.pendingImages = [...question.pendingImages, { file, preview: reader.result as string }];
      // FileReader resolves outside any template event, so poke the signal for zoneless CD.
      this.questions.update((list) => [...list]);
    };
    reader.readAsDataURL(file);
  }

  removePendingImage(question: QuestionDraft, index: number): void {
    question.pendingImages = question.pendingImages.filter((_, i) => i !== index);
  }

  submit(): void {
    if (!this.valid()) return;
    this.saving.set(true);
    this.error.set(null);

    const payload = {
      courseId: this.courseId,
      groupId: this.groupId,
      lessonId: this.lessonId,
      passPercent: Number(this.passPercent) || 50,
      title: this.title.trim(),
      description: this.description,
      durationMinutes: Number(this.durationMinutes),
      availableFromUtc: this.availableFrom ? new Date(this.availableFrom).toISOString() : null,
      availableToUtc: this.availableTo ? new Date(this.availableTo).toISOString() : null,
      status: this.status,
      questions: this.frozen() ? [] : this.questions().map((q) => ({
        questionType: q.questionType,
        questionText: q.questionText.trim(),
        points: Number(q.points),
        correctAnswer: q.correctAnswer,
        explanation: q.explanation,
        options: q.questionType === 'Mcq' ? q.options : [],
        imageIds: q.images.map((img) => img.id),
      })),
    };
    const targetId = this.id() ?? this.savedExamId;
    const request = targetId ? this.api.update(targetId, payload) : this.api.create(payload);

    request.subscribe({
      next: (exam) => {
        this.savedExamId = exam.id;
        this.uploadPendingImagesThenLeave(exam);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        const fieldError = problem?.errors ? Object.values(problem.errors)[0]?.[0] : null;
        this.error.set(fieldError ?? problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.saving.set(false);
      },
    });
  }

  /** The exam is saved; drafts and the response questions are index-aligned (payload order
   *  becomes sortOrder). Upload each question's pending figures sequentially, then leave.
   *  Every success moves the figure from pending into the draft's saved images, so a retry —
   *  or a later full re-save, which echoes saved image ids — never re-uploads or loses one. */
  private uploadPendingImagesThenLeave(exam: Exam): void {
    const uploads = this.questions().flatMap((draft, qi) => {
      const saved = exam.questions[qi];
      return saved ? draft.pendingImages.map((pending) => ({ draft, pending, questionId: saved.id })) : [];
    });
    if (uploads.length === 0) {
      void this.router.navigate(['/exams', exam.id, 'results']);
      return;
    }
    from(uploads)
      .pipe(concatMap((u) =>
        this.api.uploadQuestionImage(exam.id, u.questionId, u.pending.file, null)
          .pipe(map((info) => ({ u, info })))))
      .subscribe({
        next: ({ u, info }) => {
          u.draft.pendingImages = u.draft.pendingImages.filter((p) => p !== u.pending);
          u.draft.images = [...u.draft.images, info];
          this.questions.update((list) => [...list]);
        },
        complete: () => void this.router.navigate(['/exams', exam.id, 'results']),
        error: (response: HttpErrorResponse) => {
          const problem = response.error as ApiProblem | null;
          const detail = problem?.detail ?? problem?.title;
          this.error.set(this.i18n.t('exams.imageUploadFailed') + (detail ? ` ${detail}` : ''));
          this.saving.set(false);
        },
      });
  }
}
