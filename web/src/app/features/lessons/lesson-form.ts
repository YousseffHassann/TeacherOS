import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormArray, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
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
        <div class="schedule-heading">
          <label>Group sessions</label>
          <button class="btn btn-outline" type="button" (click)="addSession()">Add group</button>
        </div>
        <p class="muted">Use one row per group. Each group can have its own lesson date while sharing this material.</p>
        <div class="session-row" formArrayName="sessions">
          @for (session of sessions.controls; track $index; let i = $index) {
            <div class="session-fields" [formGroupName]="i">
              <select formControlName="groupId" aria-label="Group">
                <option value="" disabled>Select group</option>
                @for (group of courseGroups(); track group.id) {
                  <option [value]="group.id">{{ group.name }}</option>
                }
              </select>
              <input type="date" formControlName="sessionDate" aria-label="Lesson date" />
              <button class="btn btn-outline" type="button" (click)="removeSession(i)">Remove</button>
            </div>
          } @empty {
            <span class="muted">No group-specific dates. This lesson is available to the whole course.</span>
          }
        </div>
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
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
     
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr)); gap: 0 1rem; }
    .schedule-heading, .session-fields { display: flex; align-items: center; gap: .75rem; }
    .schedule-heading { justify-content: space-between; }
    .session-row { display: grid; gap: .5rem; }
    .session-fields select, .session-fields input { flex: 1; }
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
    title: this.fb.nonNullable.control('', Validators.required),
    topic: this.fb.control<string | null>(null),
    sessions: this.fb.array<ReturnType<LessonFormPage['createSession']>>([]),
    summary: this.fb.control<string | null>(null),
    description: this.fb.control<string | null>(null),
    isPublished: this.fb.nonNullable.control(false),
  });

  constructor() {
    this.coursesApi.list(1, 100).subscribe((r) => this.courses.set(r.items));
    this.groupsApi.list(1, 100).subscribe((r) => this.allGroups.set(r.items));

    this.form.controls.courseId.valueChanges.subscribe((courseId) => {
      this.selectedCourseId.set(courseId);
      this.sessions.clear();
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
          title: lesson.title,
          topic: lesson.topic,
          summary: lesson.summary,
          description: lesson.description,
          isPublished: lesson.isPublished,
        }, { emitEvent: false });
        const savedSessions = lesson.sessions ?? (lesson.groupId ? [{ groupId: lesson.groupId, sessionDateUtc: lesson.lessonDateUtc }] : []);
        this.sessions.clear();
        savedSessions.forEach((session) => this.sessions.push(this.createSession(session.groupId, session.sessionDateUtc?.slice(0, 10) ?? null)));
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
      groupId: null,
      title: value.title,
      topic: value.topic,
      lessonDateUtc: null,
      summary: value.summary,
      description: value.description,
      isPublished: value.isPublished,
      sessions: value.sessions
        .filter((session) => !!session.groupId)
        .map((session) => ({ groupId: session.groupId!, sessionDateUtc: session.sessionDate ? `${session.sessionDate}T00:00:00Z` : null })),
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

  protected get sessions(): FormArray<ReturnType<LessonFormPage['createSession']>> {
    return this.form.controls.sessions;
  }

  protected addSession(): void {
    this.sessions.push(this.createSession('', null));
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
