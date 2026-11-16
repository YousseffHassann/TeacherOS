import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AssignmentsApi, NotificationsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, Assignment, SubmissionRosterEntry, WhatsAppContact } from '../../core/models';
import { WhatsAppShareList } from '../notifications/whatsapp-share';
import { AnswerPhotos } from '../science/answer-photos';
import { MathText } from '../science/math-text';

interface GradingRow extends SubmissionRosterEntry {
  draftScore: number | null;
  draftFeedback: string | null;
  expanded: boolean;
}

/** Teacher grading screen: full roster (missing students included) with inline grading. */
@Component({
  selector: 'app-assignment-detail',
  imports: [ResponsiveTable, RouterLink, DatePipe, FormsModule, TPipe, WhatsAppShareList, MathText, AnswerPhotos],
  template: `
    @if (assignment(); as a) {
      <div class="page-head">
        <div>
          <h1>{{ a.title }}</h1>
          <p class="muted">
            {{ a.courseTitle }}{{ a.groupName ? ' — ' + a.groupName : '' }}
            @if (a.dueDateUtc) { · {{ 'assign.due' | t }}: {{ a.dueDateUtc | date: 'medium' }} }
            · {{ 'assign.maxScore' | t }}: {{ a.maxScore }}
            <span class="badge" [class.badge-ok]="a.status === 'Published'" [class.badge-off]="a.status !== 'Published'">
              {{ 'assess.' + a.status | t }}
            </span>
          </p>
        </div>
        <div class="head-actions">
          <button class="btn btn-outline" [disabled]="busy()" (click)="remind()">{{ 'notif.remindMissing' | t }}</button>
          <a class="btn btn-outline" [routerLink]="['/assignments', a.id, 'edit']">{{ 'common.edit' | t }}</a>
          <a class="btn btn-outline" routerLink="/assignments">{{ 'common.back' | t }}</a>
        </div>
      </div>

      @if (message()) {
        <div class="alert" [class.alert-ok]="!isError()" [class.alert-danger]="isError()">{{ message() }}</div>
      }

      <app-whatsapp-share [contacts]="whatsAppContacts()" />

      <div class="card">
        <h3>{{ 'assign.submissions' | t }}</h3>
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'parents.student' | t }}</th>
              <th>{{ 'common.status' | t }}</th>
              <th>{{ 'assign.score' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (row of rows(); track row.studentId) {
              <tr>
                <td>{{ i18n.name(row.studentName, row.studentNameAr) }}</td>
                <td>
                  @if (row.submissionId === null) {
                    <span class="badge badge-danger">{{ 'assign.missing' | t }}</span>
                  } @else if (row.status === 'Late') {
                    <span class="badge badge-warn">{{ 'assign.late' | t }}</span>
                  } @else {
                    <span class="badge badge-ok">{{ 'assign.submitted' | t }}</span>
                  }
                </td>
                <td>{{ row.score !== null ? row.score + ' / ' + a.maxScore : '—' }}</td>
                <td>
                  @if (row.submissionId !== null) {
                    <button class="btn btn-outline btn-small" (click)="toggle(row)">
                      {{ (row.expanded ? 'common.cancel' : 'assign.saveGrade') | t }}
                    </button>
                  }
                </td>
              </tr>
              @if (row.expanded) {
                <tr class="grade-row">
                  <td colspan="4">
                    <div class="answer-box">
                      <strong>{{ 'assign.answer' | t }}:</strong>
                      <!-- Students write with the symbol keyboard, so the text may carry formulas. -->
                      @if (row.textAnswer) {
                        <p><app-math-text [text]="row.textAnswer" /></p>
                      } @else if (!row.answerPhotos.length) {
                        <p>{{ 'assign.noAnswer' | t }}</p>
                      }
                      <app-answer-photos [photos]="row.answerPhotos" />
                    </div>
                    <div class="grade-inputs">
                      <label>
                        {{ 'assign.score' | t }} (0–{{ a.maxScore }})
                        <input type="number" min="0" [max]="a.maxScore" [(ngModel)]="row.draftScore" />
                      </label>
                      <label class="feedback">
                        {{ 'assign.feedback' | t }}
                        <input type="text" [(ngModel)]="row.draftFeedback" />
                      </label>
                      <button class="btn" [disabled]="row.draftScore === null || busy()" (click)="grade(row)">
                        {{ 'assign.saveGrade' | t }}
                      </button>
                    </div>
                  </td>
                </tr>
              }
            } @empty {
              <tr><td colspan="4" class="muted">{{ 'groups.noStudents' | t }}</td></tr>
            }
          </tbody>
        </table>
      </div>
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .head-actions { display: flex; gap: 0.5rem; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .grade-row td { background: var(--raised); }
    .answer-box { background: var(--raised); border: 1px solid var(--line); border-radius: 8px; padding: 0.7rem 0.9rem; margin-bottom: 0.7rem; }
    .answer-box p { margin: 0.3rem 0 0; white-space: pre-wrap; }
    .answer-box app-answer-photos { margin-top: 0.5rem; }
    .grade-inputs { display: flex; gap: 0.8rem; align-items: end; flex-wrap: wrap; }
    .grade-inputs label { display: flex; flex-direction: column; gap: 0.25rem; font-size: 0.85rem; font-weight: 600; color: var(--ink-soft); }
    .grade-inputs input { border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.6rem; }
    .grade-inputs .feedback { flex: 1; min-width: 200px; }
  `,
})
export class AssignmentDetailPage {
  readonly id = input.required<string>();

  private readonly api = inject(AssignmentsApi);
  private readonly notificationsApi = inject(NotificationsApi);
  protected readonly i18n = inject(I18n);

  protected readonly assignment = signal<Assignment | null>(null);
  protected readonly rows = signal<GradingRow[]>([]);
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly whatsAppContacts = signal<WhatsAppContact[]>([]);
  protected readonly isError = signal(false);

  constructor() {
    effect(() => this.reload(this.id()));
  }

  remind(): void {
    this.busy.set(true);
    this.notificationsApi.remindHomework(this.id()).subscribe({
      next: (result) => {
        this.message.set(`${this.i18n.t('notif.sent')} ${result.notifiedUsers} ${this.i18n.t('notif.recipients')}`);
        this.isError.set(false);
        this.whatsAppContacts.set(result.whatsAppContacts ?? []);
        this.busy.set(false);
      },
      error: () => {
        this.message.set(this.i18n.t('common.error'));
        this.isError.set(true);
        this.busy.set(false);
      },
    });
  }

  toggle(row: GradingRow): void {
    this.rows.update((rows) =>
      rows.map((r) => (r.studentId === row.studentId ? { ...r, expanded: !r.expanded } : r)),
    );
  }

  grade(row: GradingRow): void {
    if (row.draftScore === null) return;
    this.busy.set(true);
    this.api.grade(this.id(), row.studentId, row.draftScore, row.draftFeedback).subscribe({
      next: () => {
        this.message.set(null);
        this.reload(this.id());
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.message.set(problem?.detail ?? 'Grading failed.');
        this.isError.set(true);
        this.busy.set(false);
      },
    });
  }

  private reload(assignmentId: string): void {
    this.api.get(assignmentId).subscribe((a) => this.assignment.set(a));
    this.api.submissions(assignmentId).subscribe((roster) => {
      this.rows.set(roster.map((entry) => ({
        ...entry,
        draftScore: entry.score,
        draftFeedback: entry.feedback,
        expanded: false,
      })));
      this.busy.set(false);
    });
  }
}
