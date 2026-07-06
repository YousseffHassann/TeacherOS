import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { StudentPortalApi } from '../core/api.services';
import { TPipe } from '../core/i18n';
import { ApiProblem, MyAssignment } from '../core/models';

interface AssignmentRow extends MyAssignment {
  expanded: boolean;
  draft: string;
}

@Component({
  selector: 'app-portal-assignments',
  imports: [DatePipe, FormsModule, TPipe],
  template: `
    <h1>{{ 'sportal.myAssignments' | t }}</h1>

    @if (message()) {
      <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ message() }}</div>
    }

    @if (rows(); as list) {
      @for (row of list; track row.id) {
        <div class="card assignment">
          <div class="a-head" (click)="toggle(row)">
            <div>
              <h3>{{ row.title }}</h3>
              <p class="muted small">
                {{ row.courseTitle }}
                @if (row.dueDateUtc) { · {{ 'assign.due' | t }}: {{ row.dueDateUtc | date: 'medium' }} }
              </p>
            </div>
            <div class="a-side">
              @if (row.myStatus === 'Graded') {
                <span class="score">{{ row.score }} / {{ row.maxScore }}</span>
              }
              <span class="badge"
                    [class.badge-danger]="row.myStatus === 'Missing'"
                    [class.badge-ok]="row.myStatus === 'Submitted' || row.myStatus === 'Graded'"
                    [class.badge-warn]="row.myStatus === 'Late'">
                {{ 'sportal.status.' + row.myStatus | t }}
              </span>
            </div>
          </div>

          @if (row.expanded) {
            <div class="a-body">
              @if (row.instructions) {
                <p class="instructions">{{ row.instructions }}</p>
              }
              @if (row.myStatus === 'Graded') {
                <p><strong>{{ 'sportal.yourAnswer' | t }}:</strong> {{ row.myAnswer }}</p>
                @if (row.feedback) {
                  <div class="alert alert-ok">{{ 'sportal.teacherFeedback' | t }}: {{ row.feedback }}</div>
                }
              } @else {
                <textarea rows="4" [(ngModel)]="row.draft" [placeholder]="'sportal.writeAnswer' | t"></textarea>
                <button class="btn" [disabled]="!row.draft.trim() || busy()" (click)="submit(row)">
                  {{ (row.myStatus === 'Missing' ? 'sportal.submit' : 'sportal.resubmit') | t }}
                </button>
              }
            </div>
          }
        </div>
      } @empty {
        <p class="muted">{{ 'assign.empty' | t }}</p>
      }
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .assignment { margin-top: 0.8rem; }
    .a-head { display: flex; justify-content: space-between; align-items: center; gap: 1rem; cursor: pointer; }
    .a-head h3 { margin: 0; }
    .a-side { display: flex; align-items: center; gap: 0.7rem; }
    .score { font-weight: 750; color: var(--brand); }
    .small { font-size: 0.85rem; margin: 0.2rem 0 0; }
    .a-body { margin-top: 0.9rem; border-top: 1px solid var(--line); padding-top: 0.9rem; display: grid; gap: 0.7rem; }
    .instructions { white-space: pre-wrap; margin: 0; }
    textarea { border: 1px solid var(--line); border-radius: 8px; padding: 0.6rem 0.8rem; font-family: inherit; width: 100%; }
    .a-body .btn { justify-self: start; }
  `,
})
export class PortalAssignmentsPage {
  private readonly api = inject(StudentPortalApi);

  protected readonly rows = signal<AssignmentRow[] | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);

  constructor() {
    this.reload();
  }

  toggle(row: AssignmentRow): void {
    this.rows.update((list) =>
      (list ?? []).map((r) => (r.id === row.id ? { ...r, expanded: !r.expanded } : r)),
    );
  }

  submit(row: AssignmentRow): void {
    this.busy.set(true);
    this.api.submitAssignment(row.id, row.draft.trim()).subscribe({
      next: () => {
        this.message.set(null);
        this.reload('sportal.submittedOk');
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.message.set(problem?.detail ?? 'Submission failed.');
        this.isError.set(true);
        this.busy.set(false);
      },
    });
  }

  private reload(successKey?: string): void {
    this.api.assignments().subscribe((list) => {
      this.rows.set(list.map((a) => ({ ...a, expanded: false, draft: a.myAnswer ?? '' })));
      this.busy.set(false);
      if (successKey) {
        this.message.set(null);
        this.isError.set(false);
      }
    });
  }
}
