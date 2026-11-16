import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AssignmentsApi, CoursesApi, GroupsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { toLocalInput } from '../../core/local-time';
import { MasteryApi, TopicOption, topicRef } from '../../core/mastery';
import { ApiProblem, Course, Group } from '../../core/models';

@Component({
  selector: 'app-assignment-form',
  imports: [ReactiveFormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ (id() ? 'assign.edit' : 'assign.new') | t }}</h1>
      <a class="btn btn-outline" routerLink="/assignments">{{ 'common.back' | t }}</a>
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
          <label for="title">{{ 'courses.titleField' | t }}</label>
          <input id="title" formControlName="title" />
        </div>
        <div class="field">
          <label for="due">{{ 'assign.due' | t }}</label>
          <input id="due" type="datetime-local" formControlName="due" />
        </div>
        <div class="field">
          <label for="topic">{{ 'mastery.topic' | t }}</label>
          <input id="topic" list="assignment-topics" maxlength="200" formControlName="topicName"
                 [placeholder]="'mastery.topicPlaceholder' | t" />
          <datalist id="assignment-topics">
            @for (topic of topics(); track topic.id) { <option [value]="topic.name"></option> }
          </datalist>
        </div>
        <div class="field">
          <label for="maxScore">{{ 'assign.maxScore' | t }}</label>
          <input id="maxScore" type="number" min="1" formControlName="maxScore" />
        </div>
        <div class="field">
          <label for="status">{{ 'common.status' | t }}</label>
          <select id="status" formControlName="status">
            <option value="Draft">{{ 'assess.Draft' | t }}</option>
            <option value="Published">{{ 'assess.Published' | t }}</option>
            <option value="Closed">{{ 'assess.Closed' | t }}</option>
          </select>
        </div>
      </div>

      <div class="field">
        <label for="instructions">{{ 'assign.instructions' | t }}</label>
        <textarea id="instructions" formControlName="instructions" rows="4"></textarea>
      </div>

      <button class="btn" type="submit" [disabled]="form.invalid || saving()">
        {{ (saving() ? 'common.saving' : 'assign.save') | t }}
      </button>
    </form>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
     
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr)); gap: 0 1rem; }
  `,
})
export class AssignmentFormPage {
  readonly id = input<string | undefined>();

  private readonly fb = inject(FormBuilder);
  private readonly api = inject(AssignmentsApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly groupsApi = inject(GroupsApi);
  private readonly masteryApi = inject(MasteryApi);
  private readonly router = inject(Router);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly courses = signal<Course[]>([]);
  protected readonly allGroups = signal<Group[]>([]);
  private readonly selectedCourseId = signal('');
  /** Suggestions for the topic input: the topics of the course's subject. */
  protected readonly topics = signal<TopicOption[]>([]);
  /** The topic as loaded, so an unchanged name is sent back by id. */
  private loadedTopic: { id: string | null; name: string | null } | null = null;

  protected readonly courseGroups = computed(() =>
    this.allGroups().filter((g) => g.courseId === this.selectedCourseId()),
  );

  protected readonly form = this.fb.group({
    courseId: this.fb.nonNullable.control(''),
    groupId: this.fb.control<string | null>(null),
    title: this.fb.nonNullable.control('', Validators.required),
    due: this.fb.control<string | null>(null),
    maxScore: this.fb.nonNullable.control(10, [Validators.required, Validators.min(1)]),
    status: this.fb.nonNullable.control<'Draft' | 'Published' | 'Closed'>('Draft'),
    instructions: this.fb.control<string | null>(null),
    topicName: this.fb.nonNullable.control(''),
  });

  constructor() {
    this.coursesApi.list(1, 100).subscribe((r) => this.courses.set(r.items));
    this.groupsApi.list(1, 100).subscribe((r) => this.allGroups.set(r.items));

    this.form.controls.courseId.valueChanges.subscribe((courseId) => {
      this.selectedCourseId.set(courseId);
      this.form.patchValue({ groupId: null }, { emitEvent: false });
      this.loadTopics(courseId);
    });

    effect(() => {
      const assignmentId = this.id();
      if (!assignmentId) {
        this.form.controls.courseId.addValidators(Validators.required);
        return;
      }
      this.api.get(assignmentId).subscribe((a) => {
        this.selectedCourseId.set(a.courseId);
        this.loadedTopic = { id: a.topicId, name: a.topicName };
        this.loadTopics(a.courseId);
        this.form.patchValue({
          courseId: a.courseId,
          groupId: a.groupId,
          title: a.title,
          due: toLocalInput(a.dueDateUtc),
          maxScore: a.maxScore,
          status: a.status,
          instructions: a.instructions,
          topicName: a.topicName ?? '',
        }, { emitEvent: false });
      });
    });
  }

  private loadTopics(courseId: string): void {
    if (!courseId) {
      this.topics.set([]);
      return;
    }
    this.masteryApi.topics(courseId).subscribe((list) => this.topics.set(list));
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
      instructions: value.instructions,
      dueDateUtc: value.due ? new Date(value.due).toISOString() : null,
      maxScore: value.maxScore,
      status: value.status,
      ...topicRef(value.topicName, this.loadedTopic ?? undefined),
    };
    const request = this.id() ? this.api.update(this.id()!, payload) : this.api.create(payload);

    request.subscribe({
      next: (a) => void this.router.navigate(['/assignments', a.id]),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.saving.set(false);
      },
    });
  }
}
