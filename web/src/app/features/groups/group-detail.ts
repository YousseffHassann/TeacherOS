import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { GroupsApi, StudentsApi } from '../../core/api.services';
import { ApiProblem, Group, GroupStudent, StudentListItem } from '../../core/models';
import { GradeLevelPipe } from '../../core/grade-levels';
import { I18n, TPipe } from '../../core/i18n';

@Component({
  selector: 'app-group-detail',
  imports: [ResponsiveTable, RouterLink, FormsModule, DatePipe, TPipe, GradeLevelPipe],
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
          <a class="btn" [routerLink]="['/groups', g.id, 'mastery']">{{ 'mastery.open' | t }}</a>
          <a class="btn btn-outline" [routerLink]="['/groups', g.id, 'wheel']">{{ 'wheel.open' | t }}</a>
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
        @if (enrollable().length > 0) {
          <input class="picker-search" type="search" [placeholder]="'common.search' | t" [(ngModel)]="filter" />
          <label class="pick-all">
            <input type="checkbox" [checked]="allSelected()" (change)="toggleAll()" />
            {{ 'groups.selectAll' | t }}
          </label>
          <div class="student-picker">
            @for (student of filtered(); track student.id) {
              <label class="pick-row">
                <input type="checkbox" [checked]="selected().has(student.id)" (change)="toggle(student.id)" />
                {{ i18n.name(student.fullName, student.fullNameAr) }}
                @if (student.gradeLevel) { <span class="muted">· {{ student.gradeLevel | gradeLevel }}</span> }
              </label>
            } @empty {
              <p class="muted">{{ 'groups.noMatches' | t }}</p>
            }
          </div>
          <div class="enroll-actions">
            <button class="btn" [disabled]="selected().size === 0 || busy()" (click)="enroll()">
              {{ 'groups.enrollBtn' | t }} ({{ selected().size }})
            </button>
          </div>
        } @else {
          <p class="muted">{{ 'groups.noEnrollable' | t }}</p>
        }
      </div>

      <div class="card">
        <h3>{{ 'groups.roster' | t }}</h3>
        @if (roster(); as students) {
          <table appResponsiveTable class="table">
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
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .head-actions { display: flex; gap: 0.5rem; flex-wrap: wrap; }
    .enroll-card { margin-bottom: 1rem; }
    .picker-search {
      width: 100%; box-sizing: border-box; margin: 0.4rem 0 0.5rem;
      border: 1px solid var(--line); border-radius: 8px; padding: 0.55rem 0.7rem;
    }
    .student-picker {
      max-height: 220px; overflow-y: auto; border: 1px solid var(--line);
      border-radius: 8px; padding: 0.35rem 0.6rem; display: grid; gap: 0.2rem;
    }
    .pick-row, .pick-all { display: flex; align-items: center; gap: 0.5rem; font-size: 0.92rem; cursor: pointer; }
    .pick-all { margin-bottom: 0.4rem; color: var(--ink-soft); }
    .enroll-actions { margin-top: 0.6rem; display: flex; justify-content: flex-end; }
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
  protected readonly selected = signal<Set<string>>(new Set());
  protected readonly filter = signal('');

  /** Active students not already actively enrolled. */
  protected readonly enrollable = computed(() => {
    const enrolledIds = new Set(
      (this.roster() ?? []).filter((e) => e.status === 'Active').map((e) => e.studentId),
    );
    return this.allStudents().filter((s) => s.isActive && !enrolledIds.has(s.id));
  });

  protected readonly filtered = computed(() => {
    const term = this.filter().trim().toLowerCase();
    if (!term) return this.enrollable();
    return this.enrollable().filter(
      (s) =>
        s.fullName.toLowerCase().includes(term) ||
        (s.fullNameAr?.toLowerCase().includes(term) ?? false),
    );
  });

  protected readonly allSelected = computed(() => {
    const chosen = this.selected();
    const list = this.filtered();
    return list.length > 0 && list.every((s) => chosen.has(s.id));
  });

  constructor() {
    this.loadStudents(1);
    effect(() => this.reload(this.id()));
  }

  toggle(studentId: string): void {
    this.selected.update((set) => {
      const next = new Set(set);
      if (!next.delete(studentId)) next.add(studentId);
      return next;
    });
  }

  /** Selects (or clears) every student currently matching the search filter. */
  toggleAll(): void {
    const visible = this.filtered().map((s) => s.id);
    this.selected.update((set) => {
      const next = new Set(set);
      if (this.allSelected()) visible.forEach((id) => next.delete(id));
      else visible.forEach((id) => next.add(id));
      return next;
    });
  }

  enroll(): void {
    const ids = [...this.selected()];
    if (ids.length === 0) return;
    this.busy.set(true);
    this.api.enroll(this.id(), ids).subscribe({
      next: (result) => {
        this.notify(`${result.enrolledCount} ${this.i18n.t('groups.enrolledOk')}`, false);
        this.selected.set(new Set());
        this.filter.set('');
        this.reload(this.id());
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.notify(problem?.detail ?? this.i18n.t('groups.enrollFailed'), true);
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

  /** Loads every page of students so "select all" covers the whole roster pool. */
  private loadStudents(page: number): void {
    this.studentsApi.list(page, 100).subscribe((r) => {
      this.allStudents.update((list) => (page === 1 ? r.items : [...list, ...r.items]));
      if (page < r.totalPages) this.loadStudents(page + 1);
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
