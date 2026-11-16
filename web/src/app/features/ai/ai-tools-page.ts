import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import {
  AiApi,
  AssignmentsApi,
  CoursesApi,
  ExamsApi,
  GroupsApi,
  StudentsApi,
} from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { MathText } from '../science/math-text';
import {
  AiHistoryItem,
  ApiProblem,
  Course,
  GeneratedExam,
  Group,
  StudentListItem,
} from '../../core/models';

type AiTab = 'exam' | 'homework' | 'summary' | 'parent' | 'history';

/**
 * AI tools for teachers. Every output lands in an editable state — a draft exam that
 * opens in the exam builder, a draft assignment, or editable text with a copy button.
 * Nothing is published or sent automatically.
 */
@Component({
  selector: 'app-ai-tools',
  imports: [ResponsiveTable, FormsModule, DatePipe, TPipe, MathText],
  template: `
    <div class="page-head">
      <h1>{{ 'ai.title' | t }} ✨</h1>
    </div>

    <div class="tabs no-print">
      @for (t of tabs; track t) {
        <button class="tab" [class.active]="tab() === t" (click)="switchTab(t)">
          {{ 'ai.tab.' + t | t }}
        </button>
      }
    </div>

    @if (error()) {
      <div class="alert alert-danger">{{ error() }}</div>
    }
    @if (offline()) {
      <div class="alert alert-warn">{{ 'ai.offlineNote' | t }}</div>
    }

    <!-- ===================== EXAM ===================== -->
    @if (tab() === 'exam') {
      <div class="card form-card">
        <div class="grid">
          <div class="field"><label>{{ 'ai.subject' | t }}</label><input [(ngModel)]="exam.subject" /></div>
          <div class="field"><label>{{ 'ai.gradeLevel' | t }}</label><input [(ngModel)]="exam.gradeLevel" /></div>
          <div class="field"><label>{{ 'ai.topic' | t }}</label><input [(ngModel)]="exam.topic" /></div>
          <div class="field">
            <label>{{ 'ai.difficulty' | t }}</label>
            <select [(ngModel)]="exam.difficulty">
              <option value="Easy">{{ 'ai.diff.Easy' | t }}</option>
              <option value="Medium">{{ 'ai.diff.Medium' | t }}</option>
              <option value="Hard">{{ 'ai.diff.Hard' | t }}</option>
            </select>
          </div>
          <div class="field"><label>{{ 'ai.questionCount' | t }}</label><input type="number" min="1" max="30" [(ngModel)]="exam.questionCount" /></div>
          <div class="field">
            <label>{{ 'ai.language' | t }}</label>
            <select [(ngModel)]="exam.language">
              <option value="en">{{ 'ai.lang.en' | t }}</option>
              <option value="ar">{{ 'ai.lang.ar' | t }}</option>
              <option value="fr">{{ 'ai.lang.fr' | t }}</option>
            </select>
          </div>
        </div>
        <div class="field">
          <label>{{ 'ai.questionTypes' | t }}</label>
          <div class="chips">
            @for (qt of allQuestionTypes; track qt) {
              <label class="chip" [class.on]="exam.types.includes(qt)">
                <input type="checkbox" hidden [checked]="exam.types.includes(qt)" (change)="toggleType(qt)" />
                {{ 'exams.type.' + qt | t }}
              </label>
            }
          </div>
        </div>
        <button class="btn" [disabled]="busy() || !exam.subject || !exam.topic || exam.types.length === 0" (click)="generateExam()">
          {{ (busy() ? 'ai.generating' : 'ai.generate') | t }}
        </button>
      </div>

      @if (generatedExam(); as g) {
        <div class="card form-card result">
          <p class="muted">{{ 'ai.editHint' | t }}</p>
          <h3>{{ 'ai.questionsPreview' | t }} <span class="muted">({{ g.questions.length }} · {{ g.modelName }})</span></h3>
          @for (q of g.questions; track $index; let i = $index) {
            <div class="q">
              <strong>{{ i + 1 }}. [{{ 'exams.type.' + q.questionType | t }} · {{ q.points }}]</strong>
              <p><app-math-text [text]="q.questionText" /></p>
              @for (o of q.options; track $index; let oi = $index) {
                <div class="opt" [class.correct]="o.isCorrect">
                  <!-- Ordering lists its items in the correct sequence; students get them shuffled. -->
                  {{ q.questionType === 'Ordering' ? oi + 1 + '.' : o.isCorrect ? '✓' : '○' }}
                  <app-math-text [text]="o.optionText" />
                </div>
              }
              @if (q.correctAnswer) { <div class="muted small">→ <app-math-text [text]="q.correctAnswer" /></div> }
            </div>
          }
          <div class="draft-row">
            <select [(ngModel)]="draftCourseId">
              <option value="" disabled>{{ 'groups.selectCourse' | t }}</option>
              @for (c of courses(); track c.id) { <option [value]="c.id">{{ c.title }}</option> }
            </select>
            <input [placeholder]="'ai.draftTitle' | t" [(ngModel)]="draftTitle" />
            <button class="btn" [disabled]="!draftCourseId || !draftTitle.trim() || busy()" (click)="createExamDraft()">
              {{ 'ai.createExamDraft' | t }}
            </button>
          </div>
        </div>
      }
    }

    <!-- ===================== HOMEWORK ===================== -->
    @if (tab() === 'homework') {
      <div class="card form-card">
        <div class="grid">
          <div class="field"><label>{{ 'ai.subject' | t }}</label><input [(ngModel)]="hw.subject" /></div>
          <div class="field"><label>{{ 'ai.gradeLevel' | t }}</label><input [(ngModel)]="hw.gradeLevel" /></div>
          <div class="field"><label>{{ 'ai.topic' | t }}</label><input [(ngModel)]="hw.topic" /></div>
          <div class="field">
            <label>{{ 'ai.difficulty' | t }}</label>
            <select [(ngModel)]="hw.difficulty">
              <option value="Easy">{{ 'ai.diff.Easy' | t }}</option>
              <option value="Medium">{{ 'ai.diff.Medium' | t }}</option>
              <option value="Hard">{{ 'ai.diff.Hard' | t }}</option>
            </select>
          </div>
          <div class="field"><label>{{ 'ai.taskCount' | t }}</label><input type="number" min="1" max="20" [(ngModel)]="hw.taskCount" /></div>
          <div class="field">
            <label>{{ 'ai.language' | t }}</label>
            <select [(ngModel)]="hw.language">
              <option value="en">{{ 'ai.lang.en' | t }}</option>
              <option value="ar">{{ 'ai.lang.ar' | t }}</option>
              <option value="fr">{{ 'ai.lang.fr' | t }}</option>
            </select>
          </div>
        </div>
        <button class="btn" [disabled]="busy() || !hw.subject || !hw.topic" (click)="generateHomework()">
          {{ (busy() ? 'ai.generating' : 'ai.generate') | t }}
        </button>
      </div>

      @if (generatedText(); as text) {
        <div class="card form-card result">
          <p class="muted">{{ 'ai.editHint' | t }}</p>
          <textarea rows="10" [(ngModel)]="editableText"></textarea>
          <div class="draft-row">
            <select [(ngModel)]="draftCourseId">
              <option value="" disabled>{{ 'groups.selectCourse' | t }}</option>
              @for (c of courses(); track c.id) { <option [value]="c.id">{{ c.title }}</option> }
            </select>
            <input [placeholder]="'ai.draftTitle' | t" [(ngModel)]="draftTitle" />
            <button class="btn" [disabled]="!draftCourseId || !draftTitle.trim() || busy()" (click)="createAssignmentDraft()">
              {{ 'ai.createAssignmentDraft' | t }}
            </button>
            <button class="btn btn-outline" (click)="copy()">{{ (copied() ? 'ai.copied' : 'ai.copy') | t }}</button>
          </div>
        </div>
      }
    }

    <!-- ===================== SUMMARY ===================== -->
    @if (tab() === 'summary') {
      <div class="card form-card">
        <div class="grid">
          <div class="field"><label>{{ 'ai.subject' | t }}</label><input [(ngModel)]="sum.subject" /></div>
          <div class="field"><label>{{ 'ai.gradeLevel' | t }}</label><input [(ngModel)]="sum.gradeLevel" /></div>
          <div class="field"><label>{{ 'ai.topic' | t }}</label><input [(ngModel)]="sum.topic" /></div>
          <div class="field">
            <label>{{ 'ai.language' | t }}</label>
            <select [(ngModel)]="sum.language">
              <option value="en">{{ 'ai.lang.en' | t }}</option>
              <option value="ar">{{ 'ai.lang.ar' | t }}</option>
              <option value="fr">{{ 'ai.lang.fr' | t }}</option>
            </select>
          </div>
        </div>
        <div class="field">
          <label>{{ 'ai.lessonText' | t }}</label>
          <textarea rows="8" [(ngModel)]="sum.lessonText"></textarea>
        </div>
        <button class="btn" [disabled]="busy() || !sum.lessonText.trim()" (click)="generateSummary()">
          {{ (busy() ? 'ai.generating' : 'ai.generate') | t }}
        </button>
      </div>

      @if (generatedText()) {
        <div class="card form-card result">
          <p class="muted">{{ 'ai.editHint' | t }}</p>
          <textarea rows="12" [(ngModel)]="editableText"></textarea>
          <button class="btn btn-outline" (click)="copy()">{{ (copied() ? 'ai.copied' : 'ai.copy') | t }}</button>
        </div>
      }
    }

    <!-- ===================== PARENT MESSAGE ===================== -->
    @if (tab() === 'parent') {
      <div class="card form-card">
        <div class="grid">
          <div class="field">
            <label>{{ 'ai.student' | t }}</label>
            <select [(ngModel)]="pm.studentId">
              <option value="" disabled>{{ 'pay.selectStudent' | t }}</option>
              @for (s of students(); track s.id) { <option [value]="s.id">{{ i18n.name(s.fullName, s.fullNameAr) }}</option> }
            </select>
          </div>
          <div class="field">
            <label>{{ 'ai.messageType' | t }}</label>
            <select [(ngModel)]="pm.messageType">
              <option value="MissingHomework">{{ 'ai.mt.MissingHomework' | t }}</option>
              <option value="Praise">{{ 'ai.mt.Praise' | t }}</option>
              <option value="AbsenceFollowUp">{{ 'ai.mt.AbsenceFollowUp' | t }}</option>
              <option value="PaymentReminder">{{ 'ai.mt.PaymentReminder' | t }}</option>
            </select>
          </div>
          <div class="field">
            <label>{{ 'ai.tone' | t }}</label>
            <select [(ngModel)]="pm.tone">
              <option value="Professional">{{ 'ai.tone.Professional' | t }}</option>
              <option value="Warm">{{ 'ai.tone.Warm' | t }}</option>
              <option value="Direct">{{ 'ai.tone.Direct' | t }}</option>
            </select>
          </div>
          <div class="field">
            <label>{{ 'ai.language' | t }}</label>
            <select [(ngModel)]="pm.language">
              <option value="en">{{ 'ai.lang.en' | t }}</option>
              <option value="ar">{{ 'ai.lang.ar' | t }}</option>
              <option value="fr">{{ 'ai.lang.fr' | t }}</option>
            </select>
          </div>
        </div>
        <div class="field">
          <label>{{ 'ai.extraContext' | t }}</label>
          <input [(ngModel)]="pm.extraContext" />
        </div>
        <div class="btn-row">
          <button class="btn" [disabled]="busy() || !pm.studentId" (click)="generateParentMessage()">
            {{ (busy() ? 'ai.generating' : 'ai.generate') | t }}
          </button>
          <button class="btn btn-outline" [disabled]="busy() || !pm.studentId" (click)="generateInsight()">
            {{ 'ai.insight' | t }}
          </button>
        </div>
      </div>

      @if (generatedText()) {
        <div class="card form-card result">
          <p class="muted">{{ 'ai.editHint' | t }}</p>
          <textarea rows="8" [(ngModel)]="editableText"></textarea>
          <button class="btn btn-outline" (click)="copy()">{{ (copied() ? 'ai.copied' : 'ai.copy') | t }}</button>
        </div>
      }
    }

    <!-- ===================== HISTORY ===================== -->
    @if (tab() === 'history') {
      <div class="card">
        @if (history(); as items) {
          @if (items.length === 0) {
            <p class="muted">{{ 'ai.historyEmpty' | t }}</p>
          } @else {
            <table appResponsiveTable class="table">
              <thead>
                <tr><th>{{ 'ai.type' | t }}</th><th>{{ 'ai.date' | t }}</th><th>{{ 'ai.model' | t }}</th><th>{{ 'common.status' | t }}</th></tr>
              </thead>
              <tbody>
                @for (item of items; track item.id) {
                  <tr (click)="showHistory(item)" class="clickable">
                    <td>{{ 'ai.tab.' + historyTab(item.type) | t }}</td>
                    <td>{{ item.createdAtUtc | date: 'medium' }}</td>
                    <td class="muted">{{ item.modelName }}</td>
                    <td>
                      <span class="badge" [class.badge-ok]="item.status === 'Completed'" [class.badge-danger]="item.status !== 'Completed'">
                        {{ item.status }}
                      </span>
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          }
        } @else {
          <p class="muted">{{ 'common.loading' | t }}</p>
        }
      </div>
      @if (editableText) {
        <div class="card form-card result">
          <textarea rows="10" [(ngModel)]="editableText"></textarea>
          <button class="btn btn-outline" (click)="copy()">{{ (copied() ? 'ai.copied' : 'ai.copy') | t }}</button>
        </div>
      }
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .tabs { display: flex; gap: 0.4rem; margin-bottom: 1rem; flex-wrap: wrap; }
    .tab {
      border: 1px solid var(--line); background: var(--card); border-radius: 999px;
      padding: 0.4rem 1rem; cursor: pointer; font-weight: 600; font-size: 0.9rem; color: var(--ink-soft);
    }
    .tab.active { background: var(--brand); color: var(--on-brand); border-color: var(--brand); }
     
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 200px), 1fr)); gap: 0 1rem; }
    .field input, .field select, .field textarea { width: 100%; }
    textarea { border: 1px solid var(--line); border-radius: 8px; padding: 0.6rem 0.8rem; font-family: inherit; width: 100%; }
    .chips { display: flex; gap: 0.4rem; flex-wrap: wrap; }
    .chip {
      border: 1px solid var(--line); border-radius: 999px; padding: 0.3rem 0.9rem;
      cursor: pointer; font-size: 0.88rem; color: var(--ink-soft);
    }
    .chip.on { background: var(--brand-soft); border-color: var(--brand); color: var(--brand); font-weight: 600; }
    .result { margin-top: 1rem; }
    .q { border-top: 1px solid var(--line); padding: 0.7rem 0; }
    .q p { margin: 0.25rem 0; }
    .opt { padding-inline-start: 1rem; color: var(--ink-soft); }
    .opt.correct { color: var(--ok); font-weight: 600; }
    .small { font-size: 0.85rem; }
    .draft-row { display: flex; gap: 0.6rem; margin-top: 0.9rem; flex-wrap: wrap; }
    .draft-row select, .draft-row input { flex: 1; min-width: 150px; border: 1px solid var(--line); border-radius: 8px; padding: 0.5rem 0.7rem; }
    .btn-row { display: flex; gap: 0.6rem; }
    .clickable { cursor: pointer; }
  `,
})
export class AiToolsPage {
  private readonly api = inject(AiApi);
  private readonly examsApi = inject(ExamsApi);
  private readonly assignmentsApi = inject(AssignmentsApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly studentsApi = inject(StudentsApi);
  private readonly router = inject(Router);
  protected readonly i18n = inject(I18n);

  protected readonly tabs: AiTab[] = ['exam', 'homework', 'summary', 'parent', 'history'];
  protected readonly allQuestionTypes = ['Mcq', 'TrueFalse', 'ShortAnswer', 'Essay', 'Ordering'];

  protected readonly tab = signal<AiTab>('exam');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly offline = signal(false);
  protected readonly copied = signal(false);
  protected readonly generatedExam = signal<GeneratedExam | null>(null);
  protected readonly generatedText = signal<string | null>(null);
  protected readonly history = signal<AiHistoryItem[] | null>(null);
  protected readonly courses = signal<Course[]>([]);
  protected readonly groups = signal<Group[]>([]);
  protected readonly students = signal<StudentListItem[]>([]);

  protected editableText = '';
  protected draftCourseId = '';
  protected draftTitle = '';

  protected exam = { subject: '', gradeLevel: '', topic: '', difficulty: 'Medium', questionCount: 10, language: this.i18n.lang() as string, types: ['Mcq', 'TrueFalse'] as string[] };
  protected hw = { subject: '', gradeLevel: '', topic: '', difficulty: 'Easy', taskCount: 6, language: this.i18n.lang() as string };
  protected sum = { subject: '', gradeLevel: '', topic: '', lessonText: '', language: this.i18n.lang() as string };
  protected pm = { studentId: '', messageType: 'MissingHomework', tone: 'Professional', extraContext: '', language: this.i18n.lang() as string };

  constructor() {
    this.coursesApi.list(1, 100).subscribe((r) => this.courses.set(r.items));
    this.groupsApi.list(1, 100).subscribe((r) => this.groups.set(r.items));
    this.studentsApi.list(1, 100).subscribe((r) => this.students.set(r.items));
  }

  switchTab(tab: AiTab): void {
    this.tab.set(tab);
    this.error.set(null);
    this.generatedExam.set(null);
    this.generatedText.set(null);
    this.editableText = '';
    if (tab === 'history') this.api.history().subscribe((r) => this.history.set(r.items));
  }

  toggleType(type: string): void {
    this.exam.types = this.exam.types.includes(type)
      ? this.exam.types.filter((t) => t !== type)
      : [...this.exam.types, type];
  }

  generateExam(): void {
    this.start();
    this.api.generateExam({
      subject: this.exam.subject, gradeLevel: this.exam.gradeLevel, topic: this.exam.topic,
      difficulty: this.exam.difficulty, questionCount: this.exam.questionCount,
      questionTypes: this.exam.types, language: this.exam.language,
    }).subscribe({
      next: (result) => {
        this.generatedExam.set(result);
        this.draftTitle = `${this.exam.topic} — ${this.exam.difficulty}`;
        this.finish(result.modelName);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  createExamDraft(): void {
    const generated = this.generatedExam();
    if (!generated) return;
    this.busy.set(true);
    this.examsApi.create({
      courseId: this.draftCourseId,
      groupId: null,
      title: this.draftTitle.trim(),
      description: null,
      durationMinutes: 30,
      availableFromUtc: null,
      availableToUtc: null,
      status: 'Draft',
      questions: generated.questions.map((q) => ({
        questionType: q.questionType,
        questionText: q.questionText,
        points: q.points,
        correctAnswer: q.correctAnswer,
        explanation: q.explanation,
        options: q.options,
      })),
    }).subscribe({
      next: (exam) => void this.router.navigate(['/exams', exam.id, 'edit']),
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  generateHomework(): void {
    this.start();
    this.api.generateHomework({
      subject: this.hw.subject, gradeLevel: this.hw.gradeLevel, topic: this.hw.topic,
      difficulty: this.hw.difficulty, taskCount: this.hw.taskCount, language: this.hw.language,
    }).subscribe({
      next: (result) => {
        this.generatedText.set(result.text);
        this.editableText = result.text;
        this.draftTitle = this.hw.topic;
        this.finish(result.modelName);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  createAssignmentDraft(): void {
    this.busy.set(true);
    this.assignmentsApi.create({
      courseId: this.draftCourseId,
      groupId: null,
      title: this.draftTitle.trim(),
      instructions: this.editableText,
      dueDateUtc: null,
      maxScore: 10,
      status: 'Draft',
    }).subscribe({
      next: (assignment) => void this.router.navigate(['/assignments', assignment.id, 'edit']),
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  generateSummary(): void {
    this.start();
    this.api.generateSummary({
      subject: this.sum.subject, gradeLevel: this.sum.gradeLevel, topic: this.sum.topic,
      lessonText: this.sum.lessonText, language: this.sum.language,
    }).subscribe({
      next: (result) => {
        this.generatedText.set(result.text);
        this.editableText = result.text;
        this.finish(result.modelName);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  generateParentMessage(): void {
    this.start();
    this.api.generateParentMessage({
      studentId: this.pm.studentId, messageType: this.pm.messageType, tone: this.pm.tone,
      extraContext: this.pm.extraContext || null, language: this.pm.language,
    }).subscribe({
      next: (result) => {
        this.generatedText.set(result.text);
        this.editableText = result.text;
        this.finish(result.modelName);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  generateInsight(): void {
    this.start();
    this.api.generateInsight(this.pm.studentId, this.pm.language).subscribe({
      next: (result) => {
        this.generatedText.set(result.text);
        this.editableText = result.text;
        this.finish(result.modelName);
      },
      error: (response: HttpErrorResponse) => this.fail(response),
    });
  }

  showHistory(item: AiHistoryItem): void {
    this.editableText = item.outputText ?? '';
  }

  protected historyTab(type: string): string {
    return type === 'Exam' ? 'exam'
      : type === 'Homework' ? 'homework'
      : type === 'Summary' ? 'summary'
      : type === 'Insight' || type === 'ParentMessage' ? 'parent'
      : 'history';
  }

  copy(): void {
    void navigator.clipboard.writeText(this.editableText).then(() => {
      this.copied.set(true);
      setTimeout(() => this.copied.set(false), 1500);
    });
  }

  private start(): void {
    this.busy.set(true);
    this.error.set(null);
    this.copied.set(false);
  }

  private finish(modelName: string): void {
    this.busy.set(false);
    this.offline.set(modelName === 'stub-offline');
  }

  private fail(response: HttpErrorResponse): void {
    const problem = response.error as ApiProblem | null;
    const fieldError = problem?.errors ? Object.values(problem.errors)[0]?.[0] : null;
    this.error.set(
      response.status === 429
        ? 'Rate limit reached — try again in a minute.'
        : fieldError ?? problem?.detail ?? this.i18n.t('common.error'));
    this.busy.set(false);
  }
}
