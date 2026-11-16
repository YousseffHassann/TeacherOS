import { ResponsiveTable } from '../../core/responsive-table';
import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, effect, inject, input, signal, ChangeDetectionStrategy } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { LessonsApi } from '../../core/api.services';
import { I18n, TPipe } from '../../core/i18n';
import { ApiProblem, Lesson, LessonPoster, LessonResource, LessonWatchReport } from '../../core/models';
import { LessonComments } from './lesson-comments';
import { LessonPosterEditor } from './lesson-poster-editor';
import { LinkEmbed } from './link-embed';
import { LessonAttendancePanel } from './lesson-attendance';
import { LessonSalesPanel } from './lesson-sales';
import { LivePanel } from './live-panel';
import { ProtectedPlayer } from './protected-player';

@Component({
  selector: 'app-lesson-detail',
  imports: [ResponsiveTable, RouterLink, DatePipe, FormsModule, TPipe, ProtectedPlayer, LinkEmbed, LessonComments, LessonPosterEditor, LivePanel, LessonSalesPanel, LessonAttendancePanel],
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

      <div class="card section">
        <app-lesson-poster [lesson]="l" (changed)="onPoster($event)" />
      </div>

      <app-lesson-sales class="no-print" [lessonId]="l.id" [lessonTitle]="l.title" [published]="l.isPublished" />

      @if (l.summary) {
        <div class="card section"><strong>{{ 'lessons.summary' | t }}:</strong> {{ l.summary }}</div>
      }

      @if (error()) {
        <div class="alert alert-danger">{{ error() }}</div>
      }

      <app-live-panel class="no-print" [lessonId]="l.id" [published]="l.isPublished" (materialsChanged)="onMaterialsChanged()" />

      <app-lesson-attendance class="no-print" [lesson]="l" />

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
          <table appResponsiveTable class="table">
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
                    @if (resource.resourceType === 'Video') {
                      <span class="limit-ctl" [title]="'lessons.viewLimit' | t">
                        👁
                        <input #lim type="number" min="1" max="100" class="limit-input"
                               [value]="resource.maxViews ?? ''" placeholder="∞" />
                        <button class="btn btn-outline btn-small" (click)="setLimit(resource, lim.value)">
                          {{ 'lessons.setLimit' | t }}
                        </button>
                      </span>
                    }
                    @if (resource.resourceType === 'Link') {
                      <a class="btn btn-outline btn-small" [href]="resource.externalUrl" target="_blank"
                         rel="noopener" [title]="'lessons.openExternal' | t">↗</a>
                    }
                    <button class="btn btn-outline btn-small" (click)="toggle(resource)">
                      {{ (activeResource()?.id === resource.id ? 'common.cancel' : (resource.resourceType === 'Video' ? 'lessons.play' : 'lessons.view')) | t }}
                    </button>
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
            @if (active.resourceType === 'Link') {
              <app-link-embed [url]="active.externalUrl ?? ''" [title]="active.fileName" />
            } @else {
              <app-protected-player
                [resourceId]="active.id"
                [resourceType]="active.resourceType"
                [pdfPreview]="active.pdfPreview"
                [fileName]="active.fileName"
              />
            }
          </div>
        }
      </div>

      @if (hasVideos()) {
        <div class="card section">
          <div class="report-head">
            <h3>{{ 'lessons.watchReport' | t }}</h3>
            <button class="btn btn-outline btn-small" (click)="toggleReport()">
              {{ (report() ? 'lessons.hideWatchReport' : 'lessons.showWatchReport') | t }}
            </button>
          </div>
          @if (report(); as rep) {
            <p class="muted hint">{{ 'lessons.watchReportHint' | t }}</p>
            @for (res of rep.resources; track res.resourceId) {
              <h4 class="report-video">🎬 {{ res.fileName }}</h4>
              <table appResponsiveTable class="table">
                <thead>
                  <tr>
                    <th>{{ 'lessons.student' | t }}</th>
                    <th>{{ 'lessons.progress' | t }}</th>
                    <th>{{ 'lessons.lastWatched' | t }}</th>
                    <th>{{ 'lessons.views' | t }}</th>
                  </tr>
                </thead>
                <tbody>
                  @for (s of res.students; track s.studentId) {
                    <tr>
                      <td>{{ i18n.name(s.studentName, s.studentNameAr) }}</td>
                      <td>
                        @if (s.completedAtUtc) {
                          <span class="badge badge-ok">✓ {{ 'lessons.watched' | t }}</span>
                        } @else {
                          <span class="progress-cell">
                            <span class="bar"><span class="fill" [style.width.%]="s.watchedPercent"></span></span>
                            {{ s.watchedPercent }}%
                          </span>
                        }
                      </td>
                      <td class="muted">
                        @if (s.lastWatchedAtUtc) {
                          {{ s.lastWatchedAtUtc | date: 'short' }}
                        } @else {
                          {{ 'lessons.notStarted' | t }}
                        }
                      </td>
                      <td>
                        {{ s.viewsUsed }}@if (res.maxViews) {&nbsp;/ {{ res.maxViews }}}
                        @if (s.viewsUsed > 0) {
                          <button class="btn btn-outline btn-small" (click)="resetViews(res.resourceId, s.studentId)">
                            {{ 'lessons.resetViews' | t }}
                          </button>
                        }
                        @if (!s.completedAtUtc) {
                          <button class="btn btn-outline btn-small" (click)="markWatched(res.resourceId, s.studentId)">
                            {{ 'lessons.markWatched' | t }}
                          </button>
                        }
                      </td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          } @else if (reportLoading()) {
            <p class="muted">{{ 'common.loading' | t }}</p>
          }
        </div>
      }

      <app-lesson-comments [lessonId]="l.id" />
    } @else {
      <p class="muted">{{ 'common.loading' | t }}</p>
    }
  `,
  changeDetection: ChangeDetectionStrategy.Eager,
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
    .report-head { display: flex; justify-content: space-between; align-items: center; gap: 0.5rem; }
    .limit-ctl { display: inline-flex; align-items: center; gap: 0.3rem; }
    .limit-input {
      width: 3.2rem; border: 1px solid var(--line); border-radius: 8px;
      padding: 0.25rem 0.4rem; font-size: 0.82rem; text-align: center;
    }
    .report-video { margin: 0.9rem 0 0.4rem; }
    .progress-cell { display: inline-flex; align-items: center; gap: 0.5rem; }
    .bar {
      display: inline-block; width: 110px; height: 8px; border-radius: 4px;
      background: var(--raised); overflow: hidden;
    }
    .fill { display: block; height: 100%; border-radius: 4px; background: var(--brand); }
  `,
})
export class LessonDetailPage {
  readonly id = input.required<string>();

  private readonly api = inject(LessonsApi);
  protected readonly i18n = inject(I18n);

  protected readonly lesson = signal<Lesson | null>(null);
  protected readonly uploading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly activeResource = signal<LessonResource | null>(null);
  protected readonly report = signal<LessonWatchReport | null>(null);
  protected readonly reportLoading = signal(false);
  protected readonly hasVideos = computed(
    () => this.lesson()?.resources.some((r) => r.resourceType === 'Video') ?? false,
  );
  protected linkUrl = '';
  protected linkTitle = '';

  constructor() {
    effect(() => this.reload(this.id()));
  }

  /** Keeps the page's copy of the lesson in step after a poster upload or removal. */
  onPoster(poster: LessonPoster): void {
    const lesson = this.lesson();
    if (lesson) this.lesson.set({ ...lesson, hasPoster: poster.hasPoster, posterUrl: poster.posterUrl });
  }

  /** A live lesson's recording was just saved: show it in the materials (and the report). */
  onMaterialsChanged(): void {
    this.reload(this.id());
    if (this.report()) this.reloadReport();
  }

  toggleReport(): void {
    if (this.report()) {
      this.report.set(null);
      return;
    }
    this.reportLoading.set(true);
    this.api.watchReport(this.id()).subscribe({
      next: (rep) => {
        this.report.set(rep);
        this.reportLoading.set(false);
      },
      error: () => this.reportLoading.set(false),
    });
  }

  /** Sets a video's per-student viewing budget; an empty input clears it (unlimited). */
  setLimit(resource: LessonResource, raw: string): void {
    const maxViews = raw.trim() === '' ? null : Number(raw);
    if (maxViews !== null && (!Number.isInteger(maxViews) || maxViews < 1 || maxViews > 100)) return;
    this.error.set(null);
    this.api.setViewLimit(this.id(), resource.id, maxViews).subscribe({
      next: (updated) => {
        const lesson = this.lesson();
        if (!lesson) return;
        this.lesson.set({
          ...lesson,
          resources: lesson.resources.map((r) => (r.id === updated.id ? { ...r, maxViews: updated.maxViews } : r)),
        });
      },
      error: (response: HttpErrorResponse) => {
        const problem = response.error as ApiProblem | null;
        this.error.set(problem?.detail ?? 'Could not set the view limit.');
      },
    });
  }

  /** Gives one student their viewing budget back, then refreshes the open report. */
  resetViews(resourceId: string, studentId: string): void {
    this.api.resetViews(resourceId, studentId).subscribe(() => this.reloadReport());
  }

  /** Credits a student with having watched the video (watched before tracking, or in class). */
  markWatched(resourceId: string, studentId: string): void {
    this.api.markWatched(resourceId, studentId).subscribe(() => this.reloadReport());
  }

  private reloadReport(): void {
    this.api.watchReport(this.id()).subscribe((rep) => this.report.set(rep));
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
