import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { concatMap, from, map } from 'rxjs';
import { CoursesApi, ExamQuestionPayload, ExamsApi, GroupsApi, LessonsApi, mediaUrl } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { toLocalInput } from '../../core/local-time';
import { MasteryApi, TopicOption, topicRef } from '../../core/mastery';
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
import { BoardPin, PinBoard, PinPosition } from '../science/pin-board';
import { ScienceInput } from '../science/science-input';
import { SketchDialog } from '../science/sketch-dialog';

/** An MCQ choice, an Ordering item (list order = correct order), or a Labeling entry: with a
 *  position it is a pin named by its text, without one a distractor in the word bank. */
interface OptionDraft {
  optionText: string;
  isCorrect: boolean;
  pinX?: number | null;
  pinY?: number | null;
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
  /** Labeling: students type each pin's name instead of picking it from the word bank. */
  typedLabels: boolean;
  /** Figures already saved on the exam question; removing one just drops the reference. */
  images: QuestionImageInfo[];
  /** Figures picked here, uploaded question-by-question once the exam is saved. */
  pendingImages: PendingImage[];
  /** The mastery-map topic, as typed (suggestions come from the course's subject). */
  topicName: string;
  /** The topic as loaded, so an unchanged name is sent back by id. */
  loadedTopic: { id: string | null; name: string | null } | null;
}

const MAX_IMAGES = 4;
const MAX_IMAGE_BYTES = 5 * 1024 * 1024; // mirrors the backend's per-image cap
const MAX_ORDER_ITEMS = 12; // mirrors ExamPayloadValidator
const MAX_PINS = 20;

const isPin = (option: OptionDraft) => option.pinX != null && option.pinY != null;

/** Exam builder: template-driven drafts keep the dynamic question list simple. */
@Component({
  selector: 'app-exam-form',
  imports: [FormsModule, RouterLink, TPipe, ScienceInput, PinBoard, SketchDialog],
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

      <!-- Only students who already started are affected, so this shows once the exam has attempts. -->
      @if (frozen() && extending()) {
        <div class="alert alert-ok">
          <p>{{ 'exams.extending' | t }}</p>
          <label class="check">
            <input type="checkbox" [(ngModel)]="grantRetakes" />
            {{ 'exams.grantRetakes' | t }}
          </label>
        </div>
      }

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
              <option value="Ordering">{{ 'exams.type.Ordering' | t }}</option>
              <option value="Labeling">{{ 'exams.type.Labeling' | t }}</option>
              <option value="Drawing">{{ 'exams.type.Drawing' | t }}</option>
            </select>
            <label class="points-field">
              <input class="points" type="number" min="0.5" step="0.5" [(ngModel)]="q.points" />
              <span>{{ 'exams.points' | t }}</span>
            </label>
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

          <app-science-input [multiline]="true" [rows]="2" [maxlength]="4000" [placeholder]="'exams.questionText' | t"
                             [value]="q.questionText" (valueChange)="q.questionText = $event ?? ''" />

          <div class="field inline topic-field">
            <label [for]="'topic-' + qi">{{ 'mastery.topic' | t }}</label>
            <input [id]="'topic-' + qi" list="exam-topics" maxlength="200" [(ngModel)]="q.topicName"
                   [placeholder]="'mastery.topicPlaceholder' | t" />
          </div>

          @if (q.images.length + q.pendingImages.length < maxImages) {
            <div class="figure-actions">
              <label class="btn btn-outline btn-small add-image">
                🖼️ {{ 'qbank.form.addImage' | t }}
                <input type="file" hidden accept=".png,.jpg,.jpeg,.webp,.gif"
                       (change)="onImagePicked(q, $event)" />
              </label>
              <button type="button" class="btn btn-outline btn-small" (click)="sketchFor.set(q)">
                ✏️ {{ 'science.drawFigure' | t }}
              </button>
            </div>
          }

          @switch (q.questionType) {
            @case ('Mcq') {
              <div class="options">
                <span class="muted small">{{ 'exams.options' | t }}</span>
                @for (option of q.options; track $index; let oi = $index) {
                  <div class="option-row">
                    <input type="radio" [name]="'correct-' + qi" [checked]="option.isCorrect"
                           (change)="setCorrect(q, oi)" [attr.aria-label]="'exams.correct' | t" />
                    <app-science-input class="option-text" [value]="option.optionText"
                                       (valueChange)="option.optionText = $event ?? ''" />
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
                <app-science-input [(value)]="q.correctAnswer" [maxlength]="4000" />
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
            @case ('Ordering') {
              <div class="options">
                <span class="muted small">{{ 'exams.orderingHint' | t }}</span>
                @for (option of q.options; track $index; let oi = $index; let lastItem = $last) {
                  <div class="option-row">
                    <span class="ord">{{ oi + 1 }}.</span>
                    <app-science-input class="option-text" [value]="option.optionText"
                                       (valueChange)="option.optionText = $event ?? ''" />
                    <button type="button" class="btn btn-outline btn-small" [disabled]="oi === 0"
                            [attr.aria-label]="'science.moveUp' | t" (click)="moveOption(q, oi, oi - 1)">▲</button>
                    <button type="button" class="btn btn-outline btn-small" [disabled]="lastItem"
                            [attr.aria-label]="'science.moveDown' | t" (click)="moveOption(q, oi, oi + 1)">▼</button>
                    <button type="button" class="btn btn-outline btn-small danger" [disabled]="q.options.length <= 2"
                            (click)="q.options.splice(oi, 1)">×</button>
                  </div>
                }
                @if (q.options.length < maxOrderItems) {
                  <button type="button" class="btn btn-outline btn-small add-row"
                          (click)="q.options.push({ optionText: '', isCorrect: false })">
                    {{ 'exams.addItem' | t }}
                  </button>
                }
              </div>
            }
            @case ('Labeling') {
              @if (boardImage(q); as boardUrl) {
                <p class="muted small">{{ 'exams.labelingHint' | t }}</p>
                <app-pin-board [imageUrl]="boardUrl" [pins]="boardPins(q)" [editable]="pinsOf(q).length < maxPins"
                               (pinAdded)="addPin(q, $event)" (pinMoved)="movePin(q, $event)" />
                <div class="options">
                  @for (pin of pinsOf(q); track $index; let pi = $index) {
                    <div class="option-row">
                      <span class="pin-no">{{ pi + 1 }}</span>
                      <input class="option-text" [(ngModel)]="pin.optionText" maxlength="1000" dir="auto"
                             [placeholder]="'exams.pinName' | t" />
                      <button type="button" class="btn btn-outline btn-small danger" (click)="removeOption(q, pin)">×</button>
                    </div>
                  }
                </div>
                <label class="check">
                  <input type="checkbox" [(ngModel)]="q.typedLabels" />
                  {{ 'exams.typedLabels' | t }}
                </label>
                @if (!q.typedLabels) {
                  <div class="options">
                    <span class="muted small">{{ 'exams.distractorsHint' | t }}</span>
                    @for (extra of distractorsOf(q); track $index) {
                      <div class="option-row">
                        <input class="option-text" [(ngModel)]="extra.optionText" maxlength="1000" dir="auto" />
                        <button type="button" class="btn btn-outline btn-small danger" (click)="removeOption(q, extra)">×</button>
                      </div>
                    }
                    <button type="button" class="btn btn-outline btn-small add-row"
                            (click)="q.options.push({ optionText: '', isCorrect: false })">
                      {{ 'exams.addDistractor' | t }}
                    </button>
                  </div>
                }
              } @else {
                <div class="alert alert-warn">{{ 'exams.labelingNeedsImage' | t }}</div>
              }
            }
            @case ('Drawing') {
              <p class="muted small">{{ 'exams.drawingHint' | t }}</p>
            }
          }
        </div>
      }
    } @else {
      <div class="questions-head">
        <h2>{{ 'mastery.questionTopics' | t }}</h2>
      </div>
      <p class="muted small model-hint">{{ 'mastery.questionTopicsHint' | t }}</p>
      <div class="card question-card">
        @for (q of questions(); track $index; let qi = $index) {
          <div class="topic-row">
            <span class="topic-q"><strong>Q{{ qi + 1 }}</strong> {{ q.questionText }}</span>
            <input list="exam-topics" maxlength="200" [(ngModel)]="q.topicName"
                   [attr.aria-label]="'mastery.topic' | t" [placeholder]="'mastery.topicPlaceholder' | t" />
          </div>
        }
        <div class="model-actions">
          @if (topicsSaved()) {
            <span class="badge badge-ok">{{ 'mastery.topicsSaved' | t }}</span>
          } @else {
            <span></span>
          }
          <button class="btn btn-outline btn-small" [disabled]="savingTopics()" (click)="saveTopics()">
            {{ (savingTopics() ? 'common.saving' : 'mastery.saveTopics') | t }}
          </button>
        </div>
      </div>
    }

    @if (frozen() && essayQuestions().length) {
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

    <datalist id="exam-topics">
      @for (topic of topics(); track topic.id) {
        <option [value]="topic.name"></option>
      }
    </datalist>

    @if (sketchFor(); as target) {
      <app-sketch-dialog (saved)="addPendingFile(target, $event); sketchFor.set(null)" (closed)="sketchFor.set(null)" />
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
     
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 200px), 1fr)); gap: 0 1rem; }
    .field textarea, .field input, .field select { width: 100%; }
    .questions-head { display: flex; justify-content: space-between; align-items: center; margin: 1.2rem 0 0.7rem; }
    .question-card { margin-bottom: 0.8rem; display: grid; gap: 0.6rem; }
    .q-head { display: flex; gap: 0.6rem; align-items: center; }
    .q-head select { border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; }
    .q-head .points { width: 80px; border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; }
    .q-head .danger { margin-inline-start: auto; }
    textarea { border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; font-family: inherit; }
    .options { display: grid; gap: 0.4rem; }
    .option-row { display: flex; gap: 0.5rem; align-items: flex-start; }
    .option-row > input[type='radio'] { margin-top: 0.75rem; }
    .option-text { flex: 1; min-width: 0; }
    input.option-text { border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; }
    .ord { min-width: 1.4rem; margin-top: 0.55rem; color: var(--ink-soft); font-weight: 600; }
    .pin-no { flex: none; width: 1.7rem; height: 1.7rem; margin-top: 0.2rem; border-radius: 50%; background: var(--brand);
              color: var(--on-brand); display: grid; place-items: center; font-size: 0.8rem; font-weight: 700; }
    .add-row { justify-self: start; }
    .figure-actions { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .check { display: flex; gap: 0.45rem; align-items: center; font-size: 0.9rem; }
    .check input { width: auto; }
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
    .model-hint { margin: 0 0 0.6rem; }
    .model-actions { display: flex; justify-content: space-between; align-items: center; gap: 0.8rem; flex-wrap: wrap; }
    .badge { justify-self: start; }
    .inline { margin: 0; }
    .points-field { display: inline-flex; align-items: center; gap: 0.35rem; font-size: 0.85rem; color: var(--ink-soft); }
    .topic-field { display: flex; flex-direction: row; gap: 0.5rem; align-items: center; }
    .topic-field label { margin: 0; white-space: nowrap; }
    .topic-field input { max-width: 22rem; }
    .topic-row { display: grid; grid-template-columns: minmax(0, 1fr) minmax(10rem, 16rem); gap: 0.6rem;
                 align-items: center; padding-block: 0.35rem; border-bottom: 1px solid var(--line); }
    .topic-row input { border: 1px solid var(--line); border-radius: 8px; padding: 0.4rem 0.6rem; width: 100%; }
    .topic-q { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    @media (max-width: 560px) { .topic-row { grid-template-columns: 1fr; } }
    .small { font-size: 0.8rem; }
    .save-row {  display: flex; justify-content: flex-end; margin-top: 0.5rem; }

    /* Phones: question headers wrap into two rows, inline fields stack, and Save stays in reach. */
    @media (max-width: 600px) {
      .questions-head { flex-wrap: wrap; gap: 0.6rem; }
      .questions-head h2 { margin: 0; font-size: 1.15rem; }
      .questions-head .btn { flex: 1 1 100%; }
      .q-head { flex-wrap: wrap; gap: 0.5rem; }
      .q-head select { flex: 1 1 calc(100% - 3rem); min-width: 0; }
      .q-head select, .q-head .points { min-height: 44px; }
      .q-head .points { width: 6rem; }
      .topic-field { flex-direction: column; align-items: stretch; gap: 0.3rem; }
      .topic-field input { max-width: none; }
      .topic-q { white-space: normal; }
      .option-row { gap: 0.35rem; }
      .option-row .btn-small { min-width: 44px; padding-inline: 0.5rem; }
      .figure-actions .btn { flex: 1 1 9rem; }
      .q-image-item { max-width: 100%; }
      .q-image-item img { max-width: 100%; }
      .model-actions .btn { flex: 1 1 100%; }
      .save-row { position: sticky; bottom: 0; z-index: 2; margin-inline: -0.25rem; padding: 0.6rem 0.25rem;
                  background: var(--bg); border-top: 1px solid var(--line); }
      .save-row .btn { flex: 1; }
    }
  `,
})
export class ExamFormPage {
  readonly id = input<string | undefined>();

  private readonly api = inject(ExamsApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly lessonsApi = inject(LessonsApi);
  private readonly masteryApi = inject(MasteryApi);
  private readonly router = inject(Router);
  private readonly i18n = inject(I18n);

  protected readonly mediaUrl = mediaUrl;
  protected readonly maxImages = MAX_IMAGES;
  protected readonly maxOrderItems = MAX_ORDER_ITEMS;
  protected readonly maxPins = MAX_PINS;
  /** The question whose "draw a figure" pad is open. */
  protected readonly sketchFor = signal<QuestionDraft | null>(null);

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
  /** Suggestions for the topic inputs: the topics of the course's subject. */
  protected readonly topics = signal<TopicOption[]>([]);
  protected readonly savingTopics = signal(false);
  protected readonly topicsSaved = signal(false);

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
  /** The closing time as saved, to tell an extension apart from any other edit. */
  private savedAvailableToUtc: string | null = null;
  protected grantRetakes = false;

  protected readonly essayQuestions = computed(() =>
    this.questions().filter((q) => q.questionType === 'Essay' && q.id),
  );

  /** Mirrors `courseId` as a signal so `courseGroups` recomputes when the course changes. */
  private readonly selectedCourseId = signal('');

  protected readonly courseGroups = computed(() =>
    this.allGroups().filter((g) => g.courseId === this.selectedCourseId()),
  );

  /** The closing time moves later and is still ahead, or is removed (mirrors Exam.IsExtendedBy). */
  protected extending(): boolean {
    if (!this.savedAvailableToUtc) return false;
    if (!this.availableTo) return true;
    const closes = new Date(this.availableTo).getTime();
    return closes > new Date(this.savedAvailableToUtc).getTime() && closes > Date.now();
  }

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
      if (q.questionType === 'Ordering')
        return q.options.length >= 2 && q.options.length <= MAX_ORDER_ITEMS &&
          q.options.every((o) => o.optionText.trim()) &&
          new Set(q.options.map((o) => o.optionText.trim())).size > 1;
      if (q.questionType === 'Labeling')
        return this.boardImage(q) !== null && this.pinsOf(q).length >= 1 &&
          this.labelingOptions(q).every((o) => o.optionText.trim());
      return true;
    });
  }

  // --- Labeling: pins live on the question's FIRST figure (saved ones come before pending ones) ---

  protected boardImage(question: QuestionDraft): string | null {
    const saved = question.images[0];
    return saved ? mediaUrl(saved.url) : (question.pendingImages[0]?.preview ?? null);
  }

  protected pinsOf(question: QuestionDraft): OptionDraft[] {
    return question.options.filter(isPin);
  }

  protected distractorsOf(question: QuestionDraft): OptionDraft[] {
    return question.options.filter((o) => !isPin(o));
  }

  protected boardPins(question: QuestionDraft): BoardPin[] {
    return this.pinsOf(question).map((pin, i) => ({ number: i + 1, x: pin.pinX!, y: pin.pinY! }));
  }

  /** What a Labeling question actually saves: its pins, plus distractors while there is a word bank. */
  private labelingOptions(question: QuestionDraft): OptionDraft[] {
    return question.typedLabels ? this.pinsOf(question) : question.options;
  }

  addPin(question: QuestionDraft, position: { x: number; y: number }): void {
    if (this.pinsOf(question).length >= MAX_PINS) return;
    question.options.push({ optionText: '', isCorrect: true, pinX: position.x, pinY: position.y });
  }

  movePin(question: QuestionDraft, move: PinPosition): void {
    const pin = this.pinsOf(question)[move.index];
    if (!pin) return;
    pin.pinX = move.x;
    pin.pinY = move.y;
  }

  removeOption(question: QuestionDraft, option: OptionDraft): void {
    question.options = question.options.filter((o) => o !== option);
  }

  moveOption(question: QuestionDraft, from: number, to: number): void {
    const [moved] = question.options.splice(from, 1);
    question.options.splice(to, 0, moved);
  }

  constructor() {
    this.coursesApi.list(1, 100).subscribe((r) => this.courses.set(r.items));
    this.groupsApi.list(1, 100).subscribe((r) => this.allGroups.set(r.items));

    effect(() => {
      const examId = this.id();
      if (!examId) return;
      this.api.get(examId).subscribe((exam) => {
        this.courseId = exam.courseId;
        this.selectedCourseId.set(exam.courseId);
        this.groupId = exam.groupId;
        this.lessonId = exam.lessonId;
        this.passPercent = exam.passPercent;
        this.loadLessons();
        this.title = exam.title;
        this.description = exam.description;
        this.durationMinutes = exam.durationMinutes;
        this.availableFrom = toLocalInput(exam.availableFromUtc);
        this.availableTo = toLocalInput(exam.availableToUtc);
        this.savedAvailableToUtc = exam.availableToUtc;
        this.status = exam.status;
        this.questions.set(exam.questions.map((q) => ({
          id: q.id,
          questionType: q.questionType,
          questionText: q.questionText,
          points: q.points,
          correctAnswer: q.correctAnswer,
          explanation: q.explanation,
          options: q.options.map((o) => ({
            optionText: o.optionText, isCorrect: o.isCorrect, pinX: o.pinX, pinY: o.pinY,
          })),
          typedLabels: q.typedLabels,
          images: q.images,
          pendingImages: [],
          topicName: q.topicName ?? '',
          loadedTopic: { id: q.topicId, name: q.topicName },
        })));
      });
      this.api.results(examId).subscribe((r) => this.frozen.set(r.attemptCount > 0));
    });
  }

  onCourseChange(): void {
    this.selectedCourseId.set(this.courseId);
    this.groupId = null;
    this.lessonId = null;
    this.loadLessons();
  }

  private loadLessons(): void {
    if (!this.courseId) {
      this.courseLessons.set([]);
      this.topics.set([]);
      return;
    }
    this.lessonsApi.list(1, 100, this.courseId).subscribe((r) => this.courseLessons.set(r.items));
    this.loadTopics();
  }

  private loadTopics(): void {
    if (this.courseId) this.masteryApi.topics(this.courseId).subscribe((list) => this.topics.set(list));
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
        typedLabels: false,
        images: [],
        pendingImages: [],
        // Questions usually come in runs on one topic, so a new one starts on the last one's.
        topicName: list.at(-1)?.topicName ?? '',
        loadedTopic: list.at(-1)?.loadedTopic ?? null,
      },
    ]);
  }

  removeQuestion(index: number): void {
    this.questions.update((list) => list.filter((_, i) => i !== index));
  }

  onTypeChange(question: QuestionDraft): void {
    // Options mean something different per type (choices / ordered items / pins + distractors).
    // Types without options leave them alone, so switching away and back loses nothing; only
    // options that were actually written carry over to another option-based type.
    const plain = question.options.filter((o) => !isPin(o) && o.optionText.trim());
    const blank = (count: number): OptionDraft[] =>
      Array.from({ length: count }, () => ({ optionText: '', isCorrect: false }));
    if (question.questionType === 'Mcq') {
      const oneCorrect = plain.filter((o) => o.isCorrect).length === 1;
      question.options = plain.length >= 2
        ? plain.map((o, i) => ({ optionText: o.optionText, isCorrect: oneCorrect ? o.isCorrect : i === 0 }))
        : [{ optionText: '', isCorrect: true }, ...blank(1)];
    } else if (question.questionType === 'Ordering') {
      question.options = plain.length >= 2
        ? plain.slice(0, MAX_ORDER_ITEMS).map((o) => ({ optionText: o.optionText, isCorrect: false }))
        : blank(3);
    } else if (question.questionType === 'Labeling') {
      // Another type's choices would be odd distractors; only pins placed earlier come back.
      question.options = question.options.filter(isPin);
    }
    if (question.questionType === 'TrueFalse') question.correctAnswer = 'true';
    else if (question.questionType !== 'ShortAnswer') question.correctAnswer = null;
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

  /** Frozen exams: topics stay editable (students never see them), saved for every question at once. */
  saveTopics(): void {
    const examId = this.id();
    if (!examId) return;
    const drafts = this.questions().filter((q) => q.id);
    this.savingTopics.set(true);
    this.topicsSaved.set(false);
    this.error.set(null);
    const items = drafts.map((q) => ({ questionId: q.id!, ...topicRef(q.topicName, q.loadedTopic ?? undefined) }));
    this.api.setQuestionTopics(examId, items).subscribe({
      next: (exam) => {
        for (const saved of exam.questions) {
          const draft = drafts.find((q) => q.id === saved.id);
          if (!draft) continue;
          draft.topicName = saved.topicName ?? '';
          draft.loadedTopic = { id: saved.topicId, name: saved.topicName };
        }
        this.questions.update((list) => [...list]);
        this.loadTopics(); // a new topic name joins the suggestions
        this.savingTopics.set(false);
        this.topicsSaved.set(true);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.savingTopics.set(false);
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
    this.addPendingFile(question, file);
  }

  /** Queues a picked or drawn figure on the question; it uploads once the exam is saved. */
  addPendingFile(question: QuestionDraft, file: File): void {
    if (question.images.length + question.pendingImages.length >= MAX_IMAGES) return;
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
      grantRetakes: this.frozen() && this.extending() && this.grantRetakes,
      status: this.status,
      questions: this.frozen() ? [] : this.questions().map((q) => ({
        questionType: q.questionType,
        questionText: q.questionText.trim(),
        points: Number(q.points),
        correctAnswer: q.correctAnswer,
        explanation: q.explanation,
        options: this.payloadOptions(q),
        imageIds: q.images.map((img) => img.id),
        typedLabels: q.questionType === 'Labeling' && q.typedLabels,
        ...topicRef(q.topicName, q.loadedTopic ?? undefined),
      })),
    };
    const targetId = this.id() ?? this.savedExamId;
    const request = targetId ? this.api.update(targetId, payload) : this.api.create(payload);

    request.subscribe({
      next: (exam) => {
        this.savedExamId = exam.id;
        // The extension is done; a re-submit from this page must not grant retakes again.
        this.savedAvailableToUtc = exam.availableToUtc;
        this.grantRetakes = false;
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

  private payloadOptions(q: QuestionDraft): ExamQuestionPayload['options'] {
    const plain = (o: OptionDraft) => ({ optionText: o.optionText.trim(), isCorrect: o.isCorrect });
    switch (q.questionType) {
      case 'Mcq':
        return q.options.map(plain);
      case 'Ordering': // list order IS the answer key
        return q.options.map((o) => ({ optionText: o.optionText.trim(), isCorrect: false }));
      case 'Labeling':
        return this.labelingOptions(q).map((o) => ({ ...plain(o), pinX: o.pinX ?? null, pinY: o.pinY ?? null }));
      default:
        return [];
    }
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
