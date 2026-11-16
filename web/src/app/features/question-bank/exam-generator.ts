import { Component, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { CoursesApi, ExamsApi, SubjectsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { ApiProblem, Course, Subject } from '../../core/models';

@Component({
  selector: 'app-exam-generator',
  imports: [FormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'qbank.gen.title' | t }}</h1>
      <a class="btn btn-outline" routerLink="/question-bank">{{ 'qbank.title' | t }}</a>
    </div>

    <div class="card form-card">
      <p class="muted hint">{{ 'qbank.gen.hint' | t }}</p>

      <label>{{ 'qbank.gen.examTitle' | t }}</label>
      <input type="text" [(ngModel)]="title" [ngModelOptions]="{ standalone: true }" />

      <div class="row">
        <div>
          <label>{{ 'qbank.gen.course' | t }}</label>
          <select [(ngModel)]="courseId" [ngModelOptions]="{ standalone: true }">
            <option value="" disabled>{{ 'qbank.gen.selectCourse' | t }}</option>
            @for (c of courses(); track c.id) { <option [value]="c.id">{{ c.title }}</option> }
          </select>
        </div>
        <div>
          <label>{{ 'qbank.subject' | t }}</label>
          <select [(ngModel)]="subjectId" [ngModelOptions]="{ standalone: true }">
            <option value="" disabled>{{ 'qbank.selectSubject' | t }}</option>
            @for (s of subjects(); track s.id) { <option [value]="s.id">{{ s.name }}</option> }
          </select>
        </div>
        <div>
          <label>{{ 'qbank.gen.duration' | t }}</label>
          <input type="number" min="1" max="600" [(ngModel)]="durationMinutes" [ngModelOptions]="{ standalone: true }" />
        </div>
      </div>

      <label>{{ 'qbank.gen.byDifficulty' | t }}</label>
      <div class="row">
        <div><span class="lbl">{{ 'qbank.diff.Easy' | t }}</span>
          <input type="number" min="0" [(ngModel)]="easy" [ngModelOptions]="{ standalone: true }" /></div>
        <div><span class="lbl">{{ 'qbank.diff.Medium' | t }}</span>
          <input type="number" min="0" [(ngModel)]="medium" [ngModelOptions]="{ standalone: true }" /></div>
        <div><span class="lbl">{{ 'qbank.diff.Hard' | t }}</span>
          <input type="number" min="0" [(ngModel)]="hard" [ngModelOptions]="{ standalone: true }" /></div>
      </div>
      <p class="muted hint">{{ 'qbank.gen.orTotal' | t }}</p>
      <input type="number" min="0" [placeholder]="'qbank.gen.total' | t"
             [(ngModel)]="total" [ngModelOptions]="{ standalone: true }" />

      <button class="btn" [disabled]="!canGenerate() || generating()" (click)="generate()">
        {{ (generating() ? 'qbank.gen.generating' : 'qbank.gen.generate') | t }}
      </button>
      @if (error()) { <p class="field-error">{{ error() }}</p> }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .form-card { display: flex; flex-direction: column; gap: 0.5rem; }
    .form-card label { font-weight: 600; margin-top: 0.5rem; }
    .row { display: flex; gap: 0.75rem; flex-wrap: wrap; }
    .row > div { display: flex; flex-direction: column; gap: 0.25rem; flex: 1; min-width: 120px; }
    .lbl { font-size: 0.82rem; }
    .form-card .btn { margin-top: 1rem; align-self: flex-start; }
  `,
})
export class ExamGeneratorPage implements OnInit {
  private readonly coursesApi = inject(CoursesApi);
  private readonly subjectsApi = inject(SubjectsApi);
  private readonly examsApi = inject(ExamsApi);
  private readonly router = inject(Router);

  protected readonly courses = signal<Course[]>([]);
  protected readonly subjects = signal<Subject[]>([]);
  protected readonly generating = signal(false);
  protected readonly error = signal<string | null>(null);

  protected title = '';
  protected courseId = '';
  protected subjectId = '';
  protected durationMinutes = 45;
  protected easy: number | null = null;
  protected medium: number | null = null;
  protected hard: number | null = null;
  protected total: number | null = null;

  ngOnInit(): void {
    this.coursesApi.list(1, 100).subscribe((r) => this.courses.set(r.items));
    this.subjectsApi.list().subscribe((s) => this.subjects.set(s));
  }

  protected canGenerate(): boolean {
    const anyCount = (this.easy ?? 0) + (this.medium ?? 0) + (this.hard ?? 0) + (this.total ?? 0);
    return !!this.title.trim() && !!this.courseId && !!this.subjectId && anyCount > 0;
  }

  protected generate(): void {
    if (!this.canGenerate()) return;
    this.generating.set(true);
    this.error.set(null);
    this.examsApi
      .generateFromBank({
        courseId: this.courseId,
        groupId: null,
        title: this.title.trim(),
        durationMinutes: this.durationMinutes,
        subjectId: this.subjectId,
        topicIds: null,
        totalQuestions: this.total || null,
        easyCount: this.easy || null,
        mediumCount: this.medium || null,
        hardCount: this.hard || null,
      })
      .subscribe({
        next: (exam) => this.router.navigate(['/exams', exam.id, 'edit']),
        error: (response: HttpErrorResponse) => {
          this.error.set((response.error as ApiProblem | null)?.detail ?? 'Generation failed.');
          this.generating.set(false);
        },
      });
  }
}
