import { ResponsiveTable } from '../../core/responsive-table';
import { Component, DestroyRef, OnInit, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { HttpErrorResponse } from '@angular/common/http';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { QuestionBankApi, SubjectsApi } from '../../core/api.services';
import { DocumentProcessingHub } from '../../core/document-processing-hub';
import { TPipe } from '../../core/i18n';
import { ApiProblem, DocumentProcessingUpdate, DocumentUpload, Subject } from '../../core/models';

@Component({
  selector: 'app-question-bank-upload',
  imports: [ResponsiveTable, FormsModule, RouterLink, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'qbank.uploadTitle' | t }}</h1>
      <a class="btn btn-outline" routerLink="/question-bank">{{ 'qbank.title' | t }}</a>
    </div>

    <div class="card form-card">
      <p class="muted hint">{{ 'qbank.uploadHint' | t }}</p>

      <label>{{ 'qbank.subject' | t }}</label>
      <select [(ngModel)]="subjectId" [ngModelOptions]="{ standalone: true }">
        <option value="" disabled>{{ 'qbank.selectSubject' | t }}</option>
        @for (s of subjects(); track s.id) {
          <option [value]="s.id">{{ s.name }}</option>
        }
      </select>

      <label>{{ 'qbank.grade' | t }}</label>
      <input type="text" [(ngModel)]="gradeLevel" [ngModelOptions]="{ standalone: true }"
             [placeholder]="'qbank.gradePlaceholder' | t" />

      <label>{{ 'qbank.file' | t }}</label>
      <input type="file" accept=".docx,.txt,.text,.md,.pdf,.png,.jpg,.jpeg,.webp,.gif" (change)="onFileChange($event)" />

      <button class="btn" [disabled]="!file || !subjectId || uploading()" (click)="upload()">
        {{ (uploading() ? 'qbank.uploading' : 'qbank.uploadBtn') | t }}
      </button>
      @if (error()) { <p class="field-error">{{ error() }}</p> }
    </div>

    <div class="card">
      <h3>{{ 'qbank.queue' | t }}</h3>
      @if (documents().length === 0) {
        <p class="muted">{{ 'qbank.queueEmpty' | t }}</p>
      } @else {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'qbank.fileName' | t }}</th>
              <th>{{ 'qbank.statusCol' | t }}</th>
              <th>{{ 'qbank.extracted' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (doc of documents(); track doc.id) {
              <tr>
                <td>{{ doc.fileName }}</td>
                <td>
                  <span class="status" [class]="'status-' + statusTone(doc.status)">
                    {{ 'qbank.status.' + doc.status | t }}
                  </span>
                  @if (doc.statusDetail) { <span class="muted detail">{{ doc.statusDetail }}</span> }
                </td>
                <td>{{ doc.extractedQuestionCount }}</td>
                <td>
                  @if (doc.status === 'ReadyForReview') {
                    <a class="btn btn-outline btn-small" routerLink="/question-bank">{{ 'qbank.review' | t }}</a>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .form-card {  display: flex; flex-direction: column; gap: 0.5rem; }
    .form-card label { font-weight: 600; margin-top: 0.5rem; }
    .form-card .btn { margin-top: 1rem; align-self: flex-start; }
    .status { display: inline-block; padding: 0.15rem 0.55rem; border-radius: 999px; font-size: 0.8rem; font-weight: 600; }
    .status-progress { background: color-mix(in srgb, var(--accent, #06c) 18%, transparent); }
    .status-done { background: color-mix(in srgb, #16a34a 20%, transparent); }
    .status-fail { background: color-mix(in srgb, #dc2626 20%, transparent); }
    .detail { margin-inline-start: 0.5rem; font-size: 0.8rem; }
    .btn-small { padding: 0.25rem 0.6rem; font-size: 0.8rem; }
  `,
})
export class QuestionBankUploadPage implements OnInit {
  private readonly api = inject(QuestionBankApi);
  private readonly subjectsApi = inject(SubjectsApi);
  private readonly hub = inject(DocumentProcessingHub);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly subjects = signal<Subject[]>([]);
  protected readonly documents = signal<DocumentUpload[]>([]);
  protected readonly uploading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected subjectId = '';
  protected gradeLevel = '';
  protected file: File | null = null;

  ngOnInit(): void {
    this.subjectsApi.list().subscribe((s) => this.subjects.set(s));
    this.reload();
    void this.hub.start();
    this.hub.updates.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((u) => this.applyUpdate(u));
  }

  protected onFileChange(event: Event): void {
    this.file = (event.target as HTMLInputElement).files?.[0] ?? null;
  }

  protected upload(): void {
    if (!this.file || !this.subjectId) return;
    this.uploading.set(true);
    this.error.set(null);
    this.api.upload(this.file, this.subjectId, this.gradeLevel.trim() || null).subscribe({
      next: (doc) => {
        this.documents.update((list) => [doc, ...list]);
        this.file = null;
        this.uploading.set(false);
      },
      error: (response: HttpErrorResponse) => {
        this.error.set((response.error as ApiProblem | null)?.detail ?? 'Upload failed.');
        this.uploading.set(false);
      },
    });
  }

  private reload(): void {
    this.api.listDocuments(1, 50).subscribe((r) => this.documents.set(r.items));
  }

  private applyUpdate(update: DocumentProcessingUpdate): void {
    let matched = false;
    this.documents.update((list) =>
      list.map((doc) => {
        if (doc.id !== update.documentId) return doc;
        matched = true;
        return {
          ...doc,
          status: update.status,
          statusDetail: update.detail,
          extractedQuestionCount: update.extractedQuestionCount,
        };
      }),
    );
    if (!matched) this.reload();
  }

  protected statusTone(status: DocumentUpload['status']): 'progress' | 'done' | 'fail' {
    if (status === 'Failed') return 'fail';
    if (status === 'Completed' || status === 'ReadyForReview') return 'done';
    return 'progress';
  }
}
