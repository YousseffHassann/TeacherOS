import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { GroupsApi, StudentsApi } from '../../core/api.services';
import { ApiProblem, Group, GroupStudent, StudentListItem } from '../../core/models';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';

@Component({
  selector: 'app-group-detail',
  imports: [RouterLink, FormsModule, DatePipe, TPipe, GradeLevelPipe],
  template: `
    @if (group(); as g) {
      <div class="page-head">
        <div>
          <h1>{{ g.name }}</h1>
          <p class="muted">
            {{ g.courseTitle }}
            @if (g.scheduleSummary) { · {{ g.scheduleSummary }} }
            @if (g.capacity) { · {{ 'groups.capacityLabel' | t }} {{ g.activeStudentCount }} / {{ g.capacity }} }
          </p>
        </div>
        <div class="head-actions">
          <a class="btn btn-outline" [routerLink]="['/groups', g.id, 'edit']">{{ 'groups.editGroup' | t }}</a>
          <a class="btn btn-outline" routerLink="/groups">{{ 'common.back' | t }}</a>
        </div>
      </div>

      @if (message()) {
        <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">
          {{ message() }}
        </div>
      }

      <div class="card enroll-card">
        <h3>{{ 'groups.enroll' | t }}</h3>
        <div class="enroll-row">
          <select [(ngModel)]="selectedStudentId">
            <option value="" disabled>{{ 'groups.selectStudent' | t }}</option>
            @for (student of enrollable(); track student.id) {
              <option [value]="student.id">{{ i18n.name(student.fullName, student.fullNameAr) }}</option>
            }
          </select>
          <button class="btn" [disabled]="!selectedStudentId || busy()" (click)="enroll()">{{ 'groups.enrollBtn' | t }}</button>
        </div>
      </div>

      <div class="card">
        <h3>{{ 'groups.roster' | t }}</h3>
        @if (roster(); as students) {
          <table class="table">
            <thead>
              <tr><th>{{ 'parents.student' | t }}</th><th>{{ 'common.grade' | t }}</th><th>{{ 'common.status' | t }}</th><th>{{ 'groups.enrolled' | t }}</th><th></th></tr>
            </thead>
            <tbody>
              @for (enrollment of students; track enrollment.studentId) {
                <tr>
                  <td>
                    <a [routerLink]="['/students', enrollment.studentId, 'edit']">{{ i18n.name(enrollment.fullName, enrollment.fullNameAr) }}</a>
                  </td>
                  <td>{{ enrollment.gradeLevel | gradeLevel }}</td>
                  <td>
                    <span class="badge"
                          [class.badge-ok]="enrollment.status === 'Active'"
                          [class.badge-off]="enrollment.status !== 'Active'">
                      {{ enrollment.status === 'Active' ? ('common.active' | t) : enrollment.status }}
                    </span>
                  </td>
                  <td>{{ enrollment.enrolledAtUtc | date: 'mediumDate' }}</td>
                  <td>
                    @if (enrollment.status === 'Active') {
                      <button class="btn btn-outline btn-small" [disabled]="busy()" (click)="drop(enrollment)">
                        {{ 'groups.drop' | t }}
                      </button>
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="5" class="muted">{{ 'groups.noStudents' | t }}</td></tr>
              }
            </tbody>
          </table>
        }
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .head-actions { display: flex; gap: 0.5rem; }
    .enroll-card { margin-bottom: 1rem; }
    .enroll-row { display: flex; gap: 0.6rem; margin-top: 0.4rem; }
    .enroll-row select { flex: 1; border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.7rem; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
  `,
})
export class GroupDetailPage {
  readonly id = input.required<string>();

  private readonly api = inject(GroupsApi);
  private readonly studentsApi = inject(StudentsApi);
  protected readonly i18n = inject(I18n);

  protected readonly group = signal<Group | null>(null);
  protected readonly roster = signal<GroupStudent[] | null>(null);
  protected readonly allStudents = signal<StudentListItem[]>([]);
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);
  protected selectedStudentId = '';

  /** Active students not already actively enrolled. */
  protected readonly enrollable = computed(() => {
    const enrolledIds = new Set(
      (this.roster() ?? []).filter((e) => e.status === 'Active').map((e) => e.studentId),
    );
    return this.allStudents().filter((s) => s.isActive && !enrolledIds.has(s.id));
  });

  constructor() {
    this.studentsApi.list(1, 100).subscribe((r) => this.allStudents.set(r.items));
    effect(() => this.reload(this.id()));
  }

  enroll(): void {
    if (!this.selectedStudentId) return;
    this.busy.set(true);
    this.api.enroll(this.id(), [this.selectedStudentId]).subscribe({
      next: (result) => {
        this.notify(`Enrolled ${result.enrolledCount} student(s).`, false);
        this.selectedStudentId = '';
        this.reload(this.id());
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.notify(problem?.detail ?? 'Enrollment failed.', true);
      },
    });
  }

  drop(enrollment: GroupStudent): void {
    this.busy.set(true);
    this.api.removeStudent(this.id(), enrollment.studentId).subscribe({
      next: () => {
        this.notify(`${this.i18n.name(enrollment.fullName, enrollment.fullNameAr)} marked as dropped.`, false);
        this.reload(this.id());
      },
      error: () => this.notify('Could not drop the student.', true),
    });
  }

  private reload(groupId: string): void {
    this.api.get(groupId).subscribe((group) => this.group.set(group));
    this.api.students(groupId).subscribe((roster) => this.roster.set(roster));
    this.busy.set(false);
  }

  private notify(text: string, error: boolean): void {
    this.message.set(text);
    this.isError.set(error);
    this.busy.set(false);
  }
}
