import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { CoursesApi, SubjectsApi } from '../../core/api.services';
import { ApiProblem, Subject } from '../../core/models';
import { TPipe } from '../../core/i18n';

@Component({
  selector: 'app-course-form',
  imports: [ReactiveFormsModule, FormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ (id() ? 'courses.edit' : 'courses.new') | t }}</h1>
      <a class="btn btn-outline" routerLink="/courses">{{ 'common.back' | t }}</a>
    </div>

    <form class="card form-card" [formGroup]="form" (ngSubmit)="submit()">
      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      <div class="field">
        <label for="subjectId">{{ 'courses.subject' | t }}</label>
        <div class="subject-row">
          <select id="subjectId" formControlName="subjectId">
            <option [ngValue]="''" disabled>{{ 'courses.selectSubject' | t }}</option>
            @for (subject of subjects(); track subject.id) {
              <option [ngValue]="subject.id">{{ subject.name }}</option>
            }
          </select>
          <button class="btn btn-outline" type="button" (click)="addingSubject.set(!addingSubject())">
            {{ 'courses.newSubject' | t }}
          </button>
        </div>
      </div>

      @if (addingSubject()) {
        <div class="field subject-add">
          <label for="newSubject">{{ 'courses.newSubjectName' | t }}</label>
          <div class="subject-row">
            <input id="newSubject" [(ngModel)]="newSubjectName" [ngModelOptions]="{ standalone: true }" placeholder="e.g. Physics" />
            <button class="btn" type="button" [disabled]="!newSubjectName.trim()" (click)="createSubject()">{{ 'common.add' | t }}</button>
          </div>
        </div>
      }

      <div class="grid">
        <div class="field">
          <label for="title">{{ 'courses.titleField' | t }}</label>
          <input id="title" formControlName="title" placeholder="Grade 11 Physics" />
        </div>
        <div class="field">
          <label for="gradeLevel">{{ 'students.gradeLevel' | t }}</label>
          <input id="gradeLevel" formControlName="gradeLevel" placeholder="Grade 11" />
        </div>
        @if (id()) {
          <div class="field">
            <label for="isActive">{{ 'common.status' | t }}</label>
            <select id="isActive" formControlName="isActive">
              <option [ngValue]="true">{{ 'common.active' | t }}</option>
              <option [ngValue]="false">{{ 'common.archived' | t }}</option>
            </select>
          </div>
        }
      </div>

      <div class="field">
        <label for="description">{{ 'courses.description' | t }}</label>
        <textarea id="description" formControlName="description" rows="3"></textarea>
      </div>

      <button class="btn" type="submit" [disabled]="form.invalid || saving()">
        {{ (saving() ? 'common.saving' : 'courses.save') | t }}
      </button>
    </form>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
     
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr)); gap: 0 1rem; }
    .subject-row { display: flex; gap: 0.5rem; }
    .subject-row select, .subject-row input { flex: 1; }
    .subject-add { background: var(--bg); border-radius: 8px; padding: 0.7rem; }
  `,
})
export class CourseFormPage {
  readonly id = input<string | undefined>();

  private readonly fb = inject(FormBuilder);
  private readonly api = inject(CoursesApi);
  private readonly subjectsApi = inject(SubjectsApi);
  private readonly router = inject(Router);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly subjects = signal<Subject[]>([]);
  protected readonly addingSubject = signal(false);
  protected newSubjectName = '';

  protected readonly form = this.fb.group({
    subjectId: this.fb.nonNullable.control('', Validators.required),
    title: this.fb.nonNullable.control('', Validators.required),
    gradeLevel: this.fb.control<string | null>(null),
    description: this.fb.control<string | null>(null),
    isActive: this.fb.nonNullable.control(true),
  });

  constructor() {
    this.subjectsApi.list().subscribe((subjects) => this.subjects.set(subjects));
    effect(() => {
      const courseId = this.id();
      if (!courseId) return;
      this.api.get(courseId).subscribe((course) =>
        this.form.patchValue({
          subjectId: course.subjectId,
          title: course.title,
          gradeLevel: course.gradeLevel,
          description: course.description,
          isActive: course.isActive,
        }),
      );
    });
  }

  createSubject(): void {
    const name = this.newSubjectName.trim();
    if (!name) return;
    this.subjectsApi.create(name).subscribe({
      next: (subject) => {
        this.subjects.update((list) => [...list, subject].sort((a, b) => a.name.localeCompare(b.name)));
        this.form.patchValue({ subjectId: subject.id });
        this.newSubjectName = '';
        this.addingSubject.set(false);
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Could not create subject.');
      },
    });
  }

  submit(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.error.set(null);

    const payload = this.form.getRawValue();
    const request = this.id() ? this.api.update(this.id()!, payload) : this.api.create(payload);

    request.subscribe({
      next: () => void this.router.navigateByUrl('/courses'),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.saving.set(false);
      },
    });
  }
}
