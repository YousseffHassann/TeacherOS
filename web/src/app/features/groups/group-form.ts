import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { CoursesApi, GroupsApi } from '../../core/api.services';
import { ApiProblem, Course } from '../../core/models';
import { TPipe } from '../../core/i18n';

@Component({
  selector: 'app-group-form',
  imports: [ReactiveFormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ (id() ? 'groups.edit' : 'groups.new') | t }}</h1>
      <a class="btn btn-outline" routerLink="/groups">{{ 'common.back' | t }}</a>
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

      <div class="grid">
        <div class="field">
          <label for="name">{{ 'groups.nameField' | t }}</label>
          <input id="name" formControlName="name" placeholder="Group A" />
        </div>
        <div class="field">
          <label for="capacity">{{ 'groups.capacity' | t }}</label>
          <input id="capacity" type="number" min="1" formControlName="capacity" />
        </div>
        <div class="field">
          <label for="scheduleSummary">{{ 'groups.schedule' | t }}</label>
          <input id="scheduleSummary" formControlName="scheduleSummary" placeholder="Mon/Wed 6 PM" />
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

      <button class="btn" type="submit" [disabled]="form.invalid || saving()">
        {{ (saving() ? 'common.saving' : 'groups.save') | t }}
      </button>
    </form>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
     
    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 220px), 1fr)); gap: 0 1rem; }
  `,
})
export class GroupFormPage {
  readonly id = input<string | undefined>();

  private readonly fb = inject(FormBuilder);
  private readonly api = inject(GroupsApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly router = inject(Router);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly courses = signal<Course[]>([]);

  protected readonly form = this.fb.group({
    courseId: this.fb.nonNullable.control(''),
    name: this.fb.nonNullable.control('', Validators.required),
    capacity: this.fb.control<number | null>(null),
    scheduleSummary: this.fb.control<string | null>(null),
    isActive: this.fb.nonNullable.control(true),
  });

  constructor() {
    this.coursesApi.list(1, 100).subscribe((r) => this.courses.set(r.items));
    effect(() => {
      const groupId = this.id();
      if (!groupId) {
        this.form.controls.courseId.addValidators(Validators.required);
        return;
      }
      this.api.get(groupId).subscribe((group) =>
        this.form.patchValue({
          name: group.name,
          capacity: group.capacity,
          scheduleSummary: group.scheduleSummary,
          isActive: group.isActive,
        }),
      );
    });
  }

  submit(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.error.set(null);

    const value = this.form.getRawValue();
    const request = this.id()
      ? this.api.update(this.id()!, value)
      : this.api.create(value);

    request.subscribe({
      next: (group) => void this.router.navigate(['/groups', group.id]),
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? problem?.title ?? 'Saving failed.');
        this.saving.set(false);
      },
    });
  }
}
