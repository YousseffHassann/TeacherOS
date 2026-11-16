import { ResponsiveTable } from '../../core/responsive-table';
import { Component, DestroyRef, effect, inject, signal, ChangeDetectionStrategy } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { CoursesApi, KnowledgeApi } from '../../core/api.services';
import { DialogService } from '../../core/dialog';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, Course, KnowledgeDocumentInfo } from '../../core/models';

/** Statuses that keep the auto-refresh polling alive. */
const PROCESSING = new Set(['Uploaded', 'Parsing', 'Chunking', 'Embedding']);

@Component({
  selector: 'app-knowledge-page',
  imports: [ResponsiveTable, DatePipe, FormsModule, TPipe],
  template: `
    <div class="page-head">
      <h1>{{ 'knowledge.title' | t }}</h1>
    </div>

    <div class="card">
      <p class="muted">{{ 'knowledge.hint' | t }}</p>

      <div class="toolbar">
        <div class="field course-field">
          <label>{{ 'knowledge.course' | t }}</label>
          <select [(ngModel)]="courseIdValue">
            <option [ngValue]="null">{{ 'knowledge.pickCourse' | t }}</option>
            @for (c of courses(); track c.id) {
              <option [ngValue]="c.id">{{ c.title }}</option>
            }
          </select>
        </div>

        <button class="btn btn-outline" [disabled]="!courseId() || importing()" (click)="importFromLessons()">
          {{ importing() ? ('knowledge.importing' | t) : ('knowledge.importLessons' | t) }}
        </button>
        <label class="btn upload-btn" [class.disabled]="!courseId() || uploading()">
          {{ uploading() ? ('knowledge.uploading' | t) : ('knowledge.upload' | t) }}
          <input type="file" hidden accept=".pdf,.docx,.txt,.md,.png,.jpg,.jpeg,.webp"
                 (change)="onFile($event)" [disabled]="!courseId() || uploading()" />
        </label>
      </div>

      @if (notice(); as n) {
        <div class="alert alert-ok">{{ n }}</div>
      }
      @if (error(); as e) {
        <div class="alert alert-danger">{{ e }}</div>
      }

      @if (courseId()) {
        <table appResponsiveTable class="table">
          <thead>
            <tr>
              <th>{{ 'knowledge.file' | t }}</th>
              <th>{{ 'knowledge.status' | t }}</th>
              <th>{{ 'knowledge.chunks' | t }}</th>
              <th>{{ 'knowledge.uploaded' | t }}</th>
              <th></th>
            </tr>
          </thead>
          <tbody>
            @for (d of documents(); track d.id) {
              <tr>
                <td>{{ d.fileName }}</td>
                <td>
                  <span class="badge" [class.badge-ok]="d.status === 'Ready'"
                        [class.badge-danger]="d.status === 'Failed'"
                        [class.badge-warn]="d.status !== 'Ready' && d.status !== 'Failed'">
                    {{ ('knowledge.s' + d.status) | t }}
                  </span>
                  @if (d.status === 'Failed' && d.statusDetail) {
                    <div class="muted small">{{ d.statusDetail }}</div>
                  }
                </td>
                <td>{{ d.chunkCount }}</td>
                <td>{{ d.createdAtUtc | date: 'medium' }}</td>
                <td class="row-actions">
                  <button class="btn btn-outline btn-sm" (click)="remove(d)">{{ 'common.delete' | t }}</button>
                </td>
              </tr>
            } @empty {
              <tr><td colspan="5" class="muted">{{ 'knowledge.empty' | t }}</td></tr>
            }
          </tbody>
        </table>
      }
    </div>
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
  styles: `
    .toolbar { display: flex; align-items: flex-end; gap: 1rem; flex-wrap: wrap; margin-bottom: 1rem; }
    .course-field { flex: 0 1 22rem; margin-bottom: 0; }
    .upload-btn { cursor: pointer; }
    .upload-btn.disabled { opacity: 0.55; cursor: not-allowed; }
    .small { font-size: 0.8rem; margin-top: 0.2rem; }
    .btn-sm { padding: 0.3rem 0.7rem; font-size: 0.85rem; }
    .row-actions { text-align: end; }
  `,
})
export class KnowledgePage {
  private readonly api = inject(KnowledgeApi);
  private readonly coursesApi = inject(CoursesApi);
  private readonly dialog = inject(DialogService);
  private readonly i18n = inject(I18n);

  protected readonly courses = signal<Course[]>([]);
  protected readonly courseId = signal<string | null>(null);
  protected readonly documents = signal<KnowledgeDocumentInfo[]>([]);
  protected readonly uploading = signal(false);
  protected readonly importing = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);

  private pollTimer: ReturnType<typeof setInterval> | null = null;

  protected get courseIdValue(): string | null { return this.courseId(); }
  protected set courseIdValue(value: string | null) {
    this.courseId.set(value);
    this.documents.set([]);
    if (value) this.reload();
  }

  constructor() {
    this.coursesApi.list(1, 100).subscribe((page) => this.courses.set(page.items));
    // Poll while any document is still processing so statuses land without a manual refresh.
    effect(() => {
      const processing = this.documents().some((d) => PROCESSING.has(d.status));
      if (processing && this.pollTimer === null) {
        this.pollTimer = setInterval(() => this.reload(), 5000);
      } else if (!processing && this.pollTimer !== null) {
        clearInterval(this.pollTimer);
        this.pollTimer = null;
      }
    });
    inject(DestroyRef).onDestroy(() => {
      if (this.pollTimer !== null) clearInterval(this.pollTimer);
    });
  }

  private reload(): void {
    const id = this.courseId();
    if (!id) return;
    // A slow response for a previous course must not overwrite the current table.
    this.api.list(id).subscribe((list) => {
      if (this.courseId() === id) this.documents.set(list);
    });
  }

  protected onFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    const id = this.courseId();
    if (!file || !id) return;

    this.uploading.set(true);
    this.error.set(null);
    this.api.upload(file, id).subscribe({
      next: () => {
        this.uploading.set(false);
        this.reload();
      },
      error: (response: HttpErrorResponse) => {
        this.uploading.set(false);
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
      },
    });
  }

  protected importFromLessons(): void {
    const id = this.courseId();
    if (!id || this.importing()) return;
    this.importing.set(true);
    this.error.set(null);
    this.notice.set(null);
    this.api.importFromLessons(id).subscribe({
      next: (result) => {
        this.importing.set(false);
        this.notice.set(
          `${this.i18n.t('knowledge.imported')} ${result.imported} · ${this.i18n.t('knowledge.skipped')} ${result.skipped}`);
        this.reload();
      },
      error: (response: HttpErrorResponse) => {
        this.importing.set(false);
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? this.i18n.t('common.error'));
      },
    });
  }

  protected async remove(document: KnowledgeDocumentInfo): Promise<void> {
    const ok = await this.dialog.confirm({
      title: this.i18n.t('knowledge.deleteTitle'),
      message: document.fileName,
      danger: true,
      confirmText: this.i18n.t('common.delete'),
    });
    if (!ok) return;
    this.api.delete(document.id).subscribe(() => this.reload());
  }
}
