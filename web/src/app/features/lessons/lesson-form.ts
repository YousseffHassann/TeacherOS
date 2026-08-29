import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { CoursesApi, GroupsApi, LessonsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { ApiProblem, Course, Group } from '../../core/models';

@Component({
  selector: 'app-lesson-form',
  imports: [ReactiveFormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ (id() ? 'lessons.edit' : 'lessons.new') | t }}</h1>
      <a class="btn btn-outline" routerLink="/lessons">{{ 'common.back' | t }}</a>
    </div>

    <form class="card form-card" [formGroup]="form" (ngSubmit)="submit()">
      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      @if (!id()) {
        <div class="field">
          <label for="courseId">{{ 'groups.course' | t }}</label>
          <select id="courseId" formControlName="courseId">
            <option [ngValue]="''" disabled>{{ 'groups.selectCourse' | t }}</option>
            @for (course of courses(); track course.id) {
              <option [ngValue]="course.id">{{ course.title }}</option>
            }
          </select>
        </div>
      }

      <div class="field">
        <label for="groupId">{{ 'lessons.group' | t }}</label>
        <select id="groupId" formControlName="groupId">
          <option [ngValue]="null">{{ 'lessons.wholeCourse' | t }}</option>
          @for (group of courseGroups(); track group.id) {
            <option [ngValue]="group.id">{{ group.name }}</option>
          }
        </select>
      </div>

      <div class="grid">
        <div class="field">
          <label for="title">{{ 'lessons.titleField' | t }}</label>
          <input id="title" formControlName="title" />
        </div>
        <div class="field">
          <label for="topic">{{ 'lessons.topic' | t }}</label>
          <input id="topic" formControlName="topic" />
        </div>
        <div class="field">
          <label for="lessonDate">{{ 'lessons.date' | t }}</label>
          <input id="lessonDate" type="date" formControlName="lessonDate" />
        </div>
        <div class="field">
          <label for="isPublished">{{ 'lessons.visibility' | t }}</label>
          <select id="isPublished" formControlName="isPublished">
            <option [ngValue]="false">{{ 'lessons.draft' | t }}</option>
            <option [ngValue]="true">{{ 'lessons.published' | t }}</option>
          </select>
        </div>
      </div>

      <div class="field">
        <label for="summary">{{ 'lessons.summary' | t }}</label>
        <textarea id="summary" formControlName="summary" rows="2"></textarea>
      </div>
      <div class="field">
        <label for="description">{{ 'lessons.description' | t }}</label>
        <textarea id="description" formControlName="description" rows="3"></textarea>
      </div>

      <button class="btn" type="submit" [disabled]="form.invalid || saving()">
        {{ (saving() ? 'common.saving' : 'lessons.save') | t }}
      </button>
    </form>
  `,
  styles: `
    .form-card { max-width: 720px; }
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 0 1rem; }
  `,
})
export class LessonFormPage {
  readonly id = input<string | undefined>();

  private readonly fb = inject(FormBuilder);
  private readonly api = inject(LessonsApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly router = inject(Router);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly courses = signal<Course[]>([]);
  protected readonly allGroups = signal<Group[]>([]);
  private readonly selectedCourseId = signal('');

  protected readonly courseGroups = computed(() =>
    this.allGroups().filter((g) => g.courseId === this.selectedCourseId()),
  );

  protected readonly form = this.fb.group({
    courseId: this.fb.nonNullable.control(''),
    groupId: this.fb.control<string | null>(null),
    title: this.fb.nonNullable.control('', Validators.required),
    topic: this.fb.control<string | null>(null),
    lessonDate: this.fb.control<string | null>(null),
    summary: this.fb.control<string | null>(null),
    description: this.fb.control<string | null>(null),
    isPublished: this.fb.nonNullable.control(false),
  });

  constructor() {
    this.coursesApi.list(1, 100).subscribe((r) => this.courses.set(r.items));
    this.groupsApi.list(1, 100).subscribe((r) => this.allGroups.set(r.items));

    this.form.controls.courseId.valueChanges.subscribe((courseId) => {
      this.selectedCourseId.set(courseId);
      this.form.patchValue({ groupId: null }, { emitEvent: false });
    });

    effect(() => {
      const lessonId = this.id();
      if (!lessonId) {
        this.form.controls.courseId.addValidators(Validators.required);
        return;
      }
      this.api.get(lessonId).subscribe((lesson) => {
        this.selectedCourseId.set(lesson.courseId);
        this.form.patchValue({
          courseId: lesson.courseId,
          groupId: lesson.groupId,
          title: lesson.title,
          topic: lesson.topic,
          lessonDate: lesson.lessonDateUtc?.slice(0, 10) ?? null,
          summary: lesson.summary,
          description: lesson.description,
          isPublished: lesson.isPublished,
        }, { emitEvent: false });
      });
    });
  }

  submit(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.error.set(null);

    const value = this.form.getRawValue();
    const payload = {
      courseId: value.courseId,
      groupId: value.groupId,
      title: value.title,
      topic: value.topic,
      lessonDateUtc: value.lessonDate ? `${value.lessonDate}T00:00:00Z` : null,
      summary: value.summary,
      description: value.description,
      isPublished: value.isPublished,
    };
    const request = this.id() ? this.api.update(this.id()!, payload) : this.api.create(payload);

    request.subscribe({
      next: (lesson) => void this.router.navigate(['/lessons', lesson.id]),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.saving.set(false);
      },
    });
  }
}
  }

  protected removeSession(index: number): void {
  this.sessions.removeAt(index);
}

  private createSession(groupId: string, sessionDate: string | null) {
  return this.fb.group({
    groupId: this.fb.nonNullable.control(groupId, Validators.required),
    sessionDate: this.fb.control<string | null>(sessionDate),
  });
}
}
