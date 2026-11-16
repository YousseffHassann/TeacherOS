import { HttpErrorResponse } from '@angular/common/http';
import { Component, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Observable } from 'rxjs';
import { StudentPortalApi } from '../core/api.services';
import { TPipe } from '../core/i18n';
import { AnswerPhoto, ApiProblem, MyAssignment } from '../core/models';
import { AnswerPhotos } from '../features/science/answer-photos';
import { MathText } from '../features/science/math-text';
import { ScienceInput } from '../features/science/science-input';

interface AssignmentRow extends MyAssignment {
  expanded: boolean;
  draft: string;
  /** A photo is still going up (or coming off) — submitting waits for it. */
  uploading: boolean;
}

const MAX_HOMEWORK_PHOTOS = 8; // mirrors AnswerPhotoStore.MaxPerAssignment

@Component({
  selector: 'app-portal-assignments',
  imports: [DatePipe, TPipe, ScienceInput, MathText, AnswerPhotos],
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
                <p class="answer"><strong>{{ 'sportal.yourAnswer' | t }}:</strong> <app-math-text [text]="row.myAnswer" /></p>
                <app-answer-photos [photos]="row.myPhotos" />
                @if (row.feedback) {
                  <div class="alert alert-ok">{{ 'sportal.teacherFeedback' | t }}: {{ row.feedback }}</div>
                }
              } @else {
                <app-science-input [multiline]="true" [rows]="4" [maxlength]="8000"
                                   [placeholder]="'sportal.writeAnswer' | t" [label]="'sportal.yourAnswer' | t"
                                   [value]="row.draft" (valueChange)="row.draft = $event ?? ''" />
                <p class="muted small">{{ 'sportal.photoAnswerHint' | t }}</p>
                <app-answer-photos [editable]="true" [max]="maxPhotos"
                                   [photos]="row.myPhotos" (photosChange)="row.myPhotos = $event"
                                   [uploader]="uploaderFor(row)" [remover]="removerFor(row)"
                                   (busyChange)="row.uploading = $event" />
                <!-- Text, photos or both: only an answer with neither is empty. -->
                <button class="btn" [disabled]="(!row.draft.trim() && !row.myPhotos.length) || row.uploading || busy()"
                        (click)="submit(row)">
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
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .assignment { margin-top: 0.8rem; }
    .a-head { display: flex; justify-content: space-between; align-items: center; gap: 1rem; cursor: pointer; }
    .a-head h3 { margin: 0; }
    .a-side { display: flex; align-items: center; gap: 0.7rem; }
    .score { font-weight: 750; color: var(--brand); }
    .small { font-size: 0.85rem; margin: 0.2rem 0 0; }
    .a-body { margin-top: 0.9rem; border-top: 1px solid var(--line); padding-top: 0.9rem; display: grid; gap: 0.7rem; }
    .instructions { white-space: pre-wrap; margin: 0; }
    .answer { margin: 0; }
    .a-body .btn { justify-self: start; }
  `,
})
export class PortalAssignmentsPage {
  private readonly api = inject(StudentPortalApi);

  protected readonly rows = signal<AssignmentRow[] | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal<string | null>(null);
  protected readonly isError = signal(false);
  protected readonly maxPhotos = MAX_HOMEWORK_PHOTOS;
  // One stable function per assignment: they are inputs of the photo strip.
  private readonly uploaders: Record<string, (file: File) => Observable<AnswerPhoto>> = {};
  private readonly removers: Record<string, (photo: AnswerPhoto) => Observable<void>> = {};

  constructor() {
    this.reload();
  }

  toggle(row: AssignmentRow): void {
    // Closing the row drops its photo strip, and with it any word that an upload finished.
    this.rows.update((list) =>
      (list ?? []).map((r) => (r.id === row.id ? { ...r, expanded: !r.expanded, uploading: false } : r)),
    );
  }

  protected uploaderFor(row: AssignmentRow): (file: File) => Observable<AnswerPhoto> {
    return (this.uploaders[row.id] ??= (file) => this.api.uploadAssignmentPhoto(row.id, file));
  }

  protected removerFor(row: AssignmentRow): (photo: AnswerPhoto) => Observable<void> {
    return (this.removers[row.id] ??= (photo) => this.api.removeAssignmentPhoto(row.id, photo.id));
  }

  submit(row: AssignmentRow): void {
    this.busy.set(true);
    this.api.submitAssignment(row.id, row.draft.trim() || null).subscribe({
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
      this.rows.set(list.map((a) => ({ ...a, expanded: false, draft: a.myAnswer ?? '', uploading: false })));
      this.busy.set(false);
      if (successKey) {
        this.message.set(null);
        this.isError.set(false);
      }
    });
  }
}
