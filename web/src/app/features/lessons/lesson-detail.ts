import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LessonsApi } from '../../core/api.services';
import { TPipe } from '../../core/i18n';
import { ApiProblem, Lesson, LessonResource } from '../../core/models';
import { LessonComments } from './lesson-comments';
import { ProtectedPlayer } from './protected-player';

@Component({
  selector: 'app-lesson-detail',
  imports: [RouterLink, FormsModule, TPipe, ProtectedPlayer, LessonComments],
  template: `
    @if (lesson(); as l) {
      <div class="page-head">
        <div>
          <h1>{{ l.title }}</h1>
          <p class="muted">
            {{ l.courseTitle }} · {{ l.groupName ?? ('lessons.wholeCourse' | t) }}
            @if (l.topic) { · {{ l.topic }} }
            <span class="badge" [class.badge-ok]="l.isPublished" [class.badge-off]="!l.isPublished">
              {{ (l.isPublished ? 'lessons.published' : 'lessons.draft') | t }}
            </span>
          </p>
        </div>
        <div class="head-actions">
          <a class="btn btn-outline" [routerLink]="['/lessons', l.id, 'edit']">{{ 'common.edit' | t }}</a>
          <a class="btn btn-outline" routerLink="/lessons">{{ 'common.back' | t }}</a>
        </div>
      </div>

      @if (l.summary) {
        <div class="card section"><strong>{{ 'lessons.summary' | t }}:</strong> {{ l.summary }}</div>
      }

      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      <div class="card section">
        <h3>{{ 'lessons.resources' | t }} <span class="badge badge-warn">{{ 'lessons.protected' | t }}</span></h3>
        <p class="muted hint">{{ 'lessons.uploadHint' | t }}</p>

        <div class="upload-row no-print">
          <label class="btn btn-outline file-btn">
            {{ (uploading() ? 'lessons.uploading' : 'lessons.upload') | t }}
            <input type="file" (change)="upload($event)" [disabled]="uploading()"
                   accept=".mp4,.webm,.pdf,.png,.jpg,.jpeg,.doc,.docx,.ppt,.pptx" hidden />
          </label>
          <input class="link-input" [placeholder]="'lessons.linkTitle' | t" [(ngModel)]="linkTitle" />
          <input class="link-input" dir="ltr" [placeholder]="'lessons.linkUrl' | t" [(ngModel)]="linkUrl" />
          <button class="btn btn-outline" [disabled]="!linkUrl.trim() || !linkTitle.trim()" (click)="addLink()">
            {{ 'lessons.addLink' | t }}
          </button>
        </div>

        @if (l.resources.length === 0) {
          <p class="muted">{{ 'lessons.noResources' | t }}</p>
        } @else {
          <table class="table">
            <tbody>
              @for (resource of l.resources; track resource.id) {
                <tr>
                  <td>
                    <span class="type-badge">{{ resource.resourceType }}</span>
                    {{ resource.fileName }}
                    @if (resource.fileSizeBytes) {
                      <span class="muted">({{ formatSize(resource.fileSizeBytes) }})</span>
                    }
                  </td>
                  <td class="row-actions">
                    @if (resource.resourceType === 'Link') {
                      <a [href]="resource.externalUrl" target="_blank" rel="noopener">{{ 'lessons.view' | t }}</a>
                    } @else {
                      <button class="btn btn-outline btn-small" (click)="toggle(resource)">
                        {{ (activeResource()?.id === resource.id ? 'common.cancel' : (resource.resourceType === 'Video' ? 'lessons.play' : 'lessons.view')) | t }}
                      </button>
                    }
                    <button class="btn btn-outline btn-small danger" (click)="remove(resource)">
                      {{ 'common.delete' | t }}
                    </button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }

        @if (activeResource(); as active) {
          <div class="player-section">
            <app-protected-player
              [resourceId]="active.id"
              [resourceType]="active.resourceType"
              [pdfPreview]="active.pdfPreview"
              [fileName]="active.fileName"
            />
          </div>
        }
      </div>

      <app-lesson-comments [lessonId]="l.id" />
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  styles: `
    .head-actions { display: flex; gap: 0.5rem; }
    .section { margin-bottom: 1rem; }
    .hint { font-size: 0.85rem; }
    .upload-row { display: flex; gap: 0.5rem; flex-wrap: wrap; margin: 0.8rem 0; }
    .file-btn { cursor: pointer; }
    .link-input { flex: 1; min-width: 140px; border: 1px solid var(--line); border-radius: 8px; padding: 0.45rem 0.7rem; }
    .type-badge {
      display: inline-block; background: var(--brand-soft); color: var(--brand);
      border-radius: 6px; padding: 0.05rem 0.5rem; font-size: 0.75rem; font-weight: 700;
      margin-inline-end: 0.4rem;
    }
    .row-actions { display: flex; gap: 0.5rem; justify-content: flex-end; }
    .btn-small { padding: 0.25rem 0.7rem; font-size: 0.82rem; }
    .danger { color: var(--danger); border-color: var(--danger); }
    .player-section { margin-top: 1rem; }
  `,
})
export class LessonDetailPage {
  readonly id = input.required<string>();

  private readonly api = inject(LessonsApi);

  protected readonly lesson = signal<Lesson | null>(null);
  protected readonly uploading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly activeResource = signal<LessonResource | null>(null);
  protected linkUrl = '';
  protected linkTitle = '';

  constructor() {
    effect(() => this.reload(this.id()));
  }

  upload(event: Event): void {
    const file = (event.target as HTMLInputElement).files?.[0];
    if (!file) return;
    this.uploading.set(true);
    this.error.set(null);
    this.api.upload(this.id(), file).subscribe({
      next: () => {
        this.uploading.set(false);
        this.reload(this.id());
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Upload failed.');
        this.uploading.set(false);
      },
    });
    (event.target as HTMLInputElement).value = '';
  }

  addLink(): void {
    this.api.addLink(this.id(), this.linkUrl.trim(), this.linkTitle.trim()).subscribe({
      next: () => {
        this.linkUrl = '';
        this.linkTitle = '';
        this.reload(this.id());
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Could not add the link.');
      },
    });
  }

  toggle(resource: LessonResource): void {
    this.activeResource.set(this.activeResource()?.id === resource.id ? null : resource);
  }

  remove(resource: LessonResource): void {
    this.api.deleteResource(this.id(), resource.id).subscribe(() => {
      if (this.activeResource()?.id === resource.id) this.activeResource.set(null);
      this.reload(this.id());
    });
  }

  protected formatSize(bytes: number): string {
    if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} KB`;
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  private reload(lessonId: string): void {
    this.api.get(lessonId).subscribe((lesson) => this.lesson.set(lesson));
  }
}
