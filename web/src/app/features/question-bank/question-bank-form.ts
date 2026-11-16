import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, computed, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { concatMap, from } from 'rxjs';
import { QuestionBankApi, SubjectsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import {
  ApiProblem,
  BankQuestionType,
  BloomLevel,
  CreateQuestionPayload,
  QuestionDifficulty,
  Subject,
} from '../../core/models';

const QUESTION_TYPES: BankQuestionType[] = [
  'Mcq', 'TrueFalse', 'FillBlank', 'ShortAnswer', 'Essay', 'Matching', 'Ordering', 'Programming', 'Mathematical',
];
const DIFFICULTIES: QuestionDifficulty[] = ['Easy', 'Medium', 'Hard'];
const BLOOM_LEVELS: BloomLevel[] = ['Remember', 'Understand', 'Apply', 'Analyze', 'Evaluate', 'Create'];

/** Types whose answer is a list of options/items rather than free text. */
const OPTION_TYPES: BankQuestionType[] = ['Mcq', 'Matching', 'Ordering'];
/** Types that need a required expected answer typed in. */
const ANSWER_REQUIRED_TYPES: BankQuestionType[] = ['FillBlank', 'ShortAnswer'];
/** Types that accept an optional model answer. */
const ANSWER_OPTIONAL_TYPES: BankQuestionType[] = ['Programming', 'Mathematical'];

interface OptionDraft {
  text: string;
  isCorrect: boolean;
}

/** A picked figure awaiting upload: kept as a File plus a base64 data-URI preview. */
interface ImageDraft {
  file: File;
  preview: string;
}

const MAX_IMAGES = 4;
const MAX_IMAGE_BYTES = 5 * 1024 * 1024; // mirrors the backend's per-image cap

/** Author a single reusable bank question by hand — the manual counterpart to document extraction. */
@Component({
  selector: 'app-question-bank-form',
  imports: [FormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'qbank.form.new' | t }}</h1>
      <a class="btn btn-outline" routerLink="/question-bank">{{ 'qbank.title' | t }}</a>
    </div>

    <div class="card form-card">
      @if (error()) { <div class="alert alert-danger">{{ error() }}</div> }

      <div class="grid">
        <div class="field">
          <label>{{ 'qbank.subject' | t }}</label>
          <select [(ngModel)]="subjectId" [ngModelOptions]="{ standalone: true }">
            <option value="" disabled>{{ 'qbank.selectSubject' | t }}</option>
            @for (s of subjects(); track s.id) { <option [value]="s.id">{{ s.name }}</option> }
          </select>
        </div>
        <div class="field">
          <label>{{ 'qbank.grade' | t }}</label>
          <input type="text" [(ngModel)]="gradeLevel" [ngModelOptions]="{ standalone: true }"
                 [placeholder]="'qbank.gradePlaceholder' | t" />
        </div>
        <div class="field">
          <label>{{ 'qbank.form.topic' | t }}</label>
          <input type="text" [(ngModel)]="topicName" [ngModelOptions]="{ standalone: true }"
                 [placeholder]="'qbank.form.topicPlaceholder' | t" />
        </div>
        <div class="field">
          <label>{{ 'qbank.form.tags' | t }}</label>
          <input type="text" [(ngModel)]="tagsText" [ngModelOptions]="{ standalone: true }"
                 [placeholder]="'qbank.form.tagsPlaceholder' | t" />
        </div>
      </div>

      <div class="grid">
        <div class="field">
          <label>{{ 'qbank.type' | t }}</label>
          <select [(ngModel)]="questionType" [ngModelOptions]="{ standalone: true }" (ngModelChange)="onTypeChange()">
            @for (qt of questionTypes; track qt) { <option [value]="qt">{{ 'qbank.qtype.' + qt | t }}</option> }
          </select>
        </div>
        <div class="field">
          <label>{{ 'qbank.difficulty' | t }}</label>
          <select [(ngModel)]="difficulty" [ngModelOptions]="{ standalone: true }">
            @for (d of difficulties; track d) { <option [value]="d">{{ 'qbank.diff.' + d | t }}</option> }
          </select>
        </div>
        <div class="field">
          <label>{{ 'qbank.marks' | t }}</label>
          <input type="number" min="0.5" step="0.5" [(ngModel)]="marks" [ngModelOptions]="{ standalone: true }" />
        </div>
        <div class="field">
          <label>{{ 'qbank.form.bloom' | t }}</label>
          <select [(ngModel)]="bloomLevel" [ngModelOptions]="{ standalone: true }">
            <option value="">{{ 'qbank.form.bloomNone' | t }}</option>
            @for (b of bloomLevels; track b) { <option [value]="b">{{ 'qbank.bloom.' + b | t }}</option> }
          </select>
        </div>
      </div>

      <div class="field">
        <label>{{ 'qbank.form.questionText' | t }}</label>
        <textarea rows="3" [(ngModel)]="questionText" [ngModelOptions]="{ standalone: true }"
                  [placeholder]="'qbank.form.questionTextPlaceholder' | t"></textarea>
      </div>

      <div class="field">
        <label>{{ 'qbank.form.images' | t }}</label>
        @if (images().length) {
          <div class="image-list">
            @for (img of images(); track $index; let ii = $index) {
              <div class="image-item">
                <img [src]="img.preview" alt="" />
                <button class="btn btn-outline btn-small danger remove-img" type="button"
                        [attr.aria-label]="'qbank.form.removeImage' | t" (click)="removeImage(ii)">×</button>
              </div>
            }
          </div>
        }
        @if (images().length < maxImages) {
          <label class="btn btn-outline btn-small file-btn">
            {{ 'qbank.form.addImage' | t }}
            <input type="file" hidden accept=".png,.jpg,.jpeg,.webp,.gif" (change)="onImagePicked($event)" />
          </label>
        }
      </div>

      @switch (questionType) {
        @case ('Mcq') {
          <div class="field">
            <label>{{ 'qbank.form.options' | t }}</label>
            <div class="options">
              @for (o of options(); track $index; let oi = $index) {
                <div class="option-row">
                  <input type="radio" name="correct" [checked]="o.isCorrect" (change)="setCorrect(oi)"
                         [attr.aria-label]="'qbank.form.correct' | t" />
                  <input class="option-text" [(ngModel)]="o.text" [ngModelOptions]="{ standalone: true }"
                         [placeholder]="'qbank.form.optionPlaceholder' | t" />
                  <button class="btn btn-outline btn-small danger" type="button"
                          [disabled]="options().length <= 2" (click)="removeOption(oi)">×</button>
                </div>
              }
            </div>
            <button class="btn btn-outline btn-small" type="button" (click)="addOption()">
              {{ 'qbank.form.addOption' | t }}
            </button>
          </div>
        }
        @case ('TrueFalse') {
          <div class="field">
            <label>{{ 'qbank.form.correctAnswer' | t }}</label>
            <select [(ngModel)]="correctAnswer" [ngModelOptions]="{ standalone: true }">
              <option value="true">{{ 'qbank.form.tfTrue' | t }}</option>
              <option value="false">{{ 'qbank.form.tfFalse' | t }}</option>
            </select>
          </div>
        }
        @default {
          @if (usesOptions()) {
            <div class="field">
              <label>{{ 'qbank.form.items' | t }}</label>
              <div class="options">
                @for (o of options(); track $index; let oi = $index) {
                  <div class="option-row">
                    <span class="ord">{{ oi + 1 }}.</span>
                    <input class="option-text" [(ngModel)]="o.text" [ngModelOptions]="{ standalone: true }"
                           [placeholder]="'qbank.form.itemPlaceholder' | t" />
                    <button class="btn btn-outline btn-small danger" type="button"
                            [disabled]="options().length <= 2" (click)="removeOption(oi)">×</button>
                  </div>
                }
              </div>
              <button class="btn btn-outline btn-small" type="button" (click)="addOption()">
                {{ 'qbank.form.addItem' | t }}
              </button>
            </div>
          } @else if (needsAnswer()) {
            <div class="field">
              <label>{{ (answerRequired() ? 'qbank.form.expectedAnswer' : 'qbank.form.expectedAnswerOptional') | t }}</label>
              <input type="text" [(ngModel)]="correctAnswer" [ngModelOptions]="{ standalone: true }" />
            </div>
          }
        }
      }

      <div class="field">
        <label>{{ 'qbank.form.explanation' | t }}</label>
        <textarea rows="2" [(ngModel)]="explanation" [ngModelOptions]="{ standalone: true }"
                  [placeholder]="'qbank.form.explanationPlaceholder' | t"></textarea>
      </div>

      <div class="save-row">
        <button class="btn" [disabled]="!valid() || saving()" (click)="submit()">
          {{ (saving() ? 'common.saving' : 'qbank.form.save') | t }}
        </button>
      </div>
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .form-card {display: flex; flex-direction: column; gap: 0.75rem; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 180px), 1fr)); gap: 0 1rem; }
    .field { display: flex; flex-direction: column; gap: 0.3rem; }
    .field label { font-weight: 600; }
    .field input, .field select, .field textarea { width: 100%; }
    textarea { border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; font-family: inherit; }
    .options { display: grid; gap: 0.4rem; margin-bottom: 0.4rem; }
    .option-row { display: flex; gap: 0.5rem; align-items: center; }
    .option-row .ord { width: 1.5rem; color: var(--muted, #888); text-align: end; }
    .option-text { flex: 1; border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .danger { color: var(--danger); border-color: var(--danger); }
    .save-row { display: flex; justify-content: flex-end; margin-top: 0.5rem; }
    .image-list { display: flex; flex-wrap: wrap; gap: 0.5rem; margin-bottom: 0.4rem; }
    .image-item { position: relative; }
    .image-item img { display: block; max-height: 140px; max-width: 220px; object-fit: contain;
                      border: 1px solid var(--line); border-radius: 8px; }
    .image-item .remove-img { position: absolute; inset-block-start: 0.25rem; inset-inline-end: 0.25rem;
                              background: var(--card, #fff); }
    .file-btn { align-self: flex-start; }
  `,
})
export class QuestionBankFormPage implements OnInit {
  private readonly api = inject(QuestionBankApi);
  private readonly subjectsApi = inject(SubjectsApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);

  protected readonly questionTypes = QUESTION_TYPES;
  protected readonly difficulties = DIFFICULTIES;
  protected readonly bloomLevels = BLOOM_LEVELS;
  protected readonly maxImages = MAX_IMAGES;

  protected readonly subjects = signal<Subject[]>([]);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly options = signal<OptionDraft[]>([]);
  protected readonly images = signal<ImageDraft[]>([]);

  /** Set once createManual succeeds, so a retry only re-runs the pending image uploads. */
  private createdQuestionId: string | null = null;

  protected subjectId = '';
  protected gradeLevel = '';
  protected topicName = '';
  protected tagsText = '';
  protected questionType: BankQuestionType = 'Mcq';
  protected difficulty: QuestionDifficulty = 'Medium';
  protected marks = 1;
  protected bloomLevel: BloomLevel | '' = '';
  protected questionText = '';
  protected correctAnswer = '';
  protected explanation = '';

  ngOnInit(): void {
    this.subjectsApi.list().subscribe((s) => this.subjects.set(s));
    this.onTypeChange();
  }

  protected readonly usesOptions = computed(() => OPTION_TYPES.includes(this.questionType));

  protected needsAnswer(): boolean {
    return ANSWER_REQUIRED_TYPES.includes(this.questionType) || ANSWER_OPTIONAL_TYPES.includes(this.questionType);
  }

  protected answerRequired(): boolean {
    return ANSWER_REQUIRED_TYPES.includes(this.questionType);
  }

  protected onTypeChange(): void {
    if (OPTION_TYPES.includes(this.questionType)) {
      if (this.options().length < 2) {
        this.options.set([
          { text: '', isCorrect: this.questionType === 'Mcq' },
          { text: '', isCorrect: false },
        ]);
      }
    } else {
      this.options.set([]);
    }
    this.correctAnswer = this.questionType === 'TrueFalse' ? 'true' : '';
  }

  protected addOption(): void {
    this.options.update((list) => [...list, { text: '', isCorrect: false }]);
  }

  protected removeOption(index: number): void {
    this.options.update((list) => list.filter((_, i) => i !== index));
  }

  protected setCorrect(index: number): void {
    this.options.update((list) => list.map((o, i) => ({ ...o, isCorrect: i === index })));
  }

  protected onImagePicked(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file || this.images().length >= MAX_IMAGES) return;
    if (file.size > MAX_IMAGE_BYTES) {
      this.error.set(this.i18n.t('qbank.imageTooLarge'));
      return;
    }
    const reader = new FileReader();
    reader.onload = () =>
      this.images.update((list) =>
        list.length < MAX_IMAGES ? [...list, { file, preview: reader.result as string }] : list,
      );
    reader.readAsDataURL(file);
  }

  protected removeImage(index: number): void {
    this.images.update((list) => list.filter((_, i) => i !== index));
  }

  protected valid(): boolean {
    if (!this.subjectId || !this.questionText.trim() || !(Number(this.marks) > 0)) return false;
    switch (this.questionType) {
      case 'Mcq':
        return this.options().length >= 2 &&
          this.options().some((o) => o.isCorrect) &&
          this.options().every((o) => o.text.trim().length > 0);
      case 'Matching':
      case 'Ordering':
        return this.options().length >= 2 && this.options().every((o) => o.text.trim().length > 0);
      case 'TrueFalse':
        return this.correctAnswer === 'true' || this.correctAnswer === 'false';
      case 'FillBlank':
      case 'ShortAnswer':
        return this.correctAnswer.trim().length > 0;
      default:
        return true;
    }
  }

  protected submit(): void {
    if (!this.valid()) return;
    this.saving.set(true);
    this.error.set(null);

    // A retry after a failed image upload must not create the question again — only the
    // still-pending uploads run against the question the first attempt already saved.
    if (this.createdQuestionId) {
      this.uploadImagesThenLeave(this.createdQuestionId);
      return;
    }

    const tags = this.tagsText.split(',').map((t) => t.trim()).filter((t) => t.length > 0);
    const choices = this.usesOptions()
      ? this.options().map((o) => ({ text: o.text.trim(), isCorrect: o.isCorrect }))
      : [];
    const answer = this.needsAnswer() || this.questionType === 'TrueFalse'
      ? this.correctAnswer.trim() || null
      : null;

    const payload: CreateQuestionPayload = {
      subjectId: this.subjectId,
      questionText: this.questionText.trim(),
      questionType: this.questionType,
      difficulty: this.difficulty,
      marks: Number(this.marks),
      correctAnswer: answer,
      explanation: this.explanation.trim() || null,
      estimatedTimeSeconds: null,
      bloomLevel: this.bloomLevel || null,
      gradeLevel: this.gradeLevel.trim() || null,
      topicName: this.topicName.trim() || null,
      tags,
      choices,
    };

    this.api.createManual(payload).subscribe({
      next: (created) => {
        this.createdQuestionId = created.id;
        this.uploadImagesThenLeave(created.id);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        const fieldError = problem?.errors ? Object.values(problem.errors)[0]?.[0] : null;
        this.error.set(fieldError ?? problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.saving.set(false);
      },
    });
  }

  /** The question exists by now; upload the picked figures one by one, then go back to the list.
   *  Each success is pruned from the drafts, so a retry re-sends only what is still pending.
   *  A failed upload leaves the (already saved) question in place — surface that honestly. */
  private uploadImagesThenLeave(questionId: string): void {
    const files = this.images().map((img) => img.file);
    if (files.length === 0) {
      void this.router.navigate(['/question-bank']);
      return;
    }
    from(files)
      .pipe(concatMap((file) => this.api.uploadImage(questionId, file, null)))
      .subscribe({
        next: () => this.images.update((list) => list.slice(1)),
        complete: () => void this.router.navigate(['/question-bank']),
        error: (response: HttpErrorResponse) => {
          const problem = response.error as ApiProblem | null;
          const detail = problem?.detail ?? problem?.title;
          this.error.set(this.i18n.t('qbank.imageUploadFailed') + (detail ? ` ${detail}` : ''));
          this.saving.set(false);
        },
      });
  }
}
